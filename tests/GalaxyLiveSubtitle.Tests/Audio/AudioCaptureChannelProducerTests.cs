using System.Buffers;
using System.Buffers.Binary;
using GalaxyLiveSubtitle.Core.Audio;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Audio;

public sealed class AudioCaptureChannelProducerTests
{
    private static byte[] Create48kStereoPcm16SineBytes(int frames, double frequencyHz = 1_000.0, short peak = 16_000)
    {
        var bytes = new byte[frames * 2 * sizeof(short)];
        for (var i = 0; i < frames; i++)
        {
            var sample = (short)(Math.Sin(2.0 * Math.PI * frequencyHz * i / 48_000.0) * peak);
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan((i * 2) * 2, 2), sample);
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan((i * 2 + 1) * 2, 2), sample);
        }

        return bytes;
    }

    private static float[] Create48kStereoFloatSine(int frames, double frequencyHz = 1_000.0, float amplitude = 0.5f)
    {
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var s = MathF.Sin((float)(2.0 * Math.PI * frequencyHz * i / 48_000.0)) * amplitude;
            samples[i * 2] = s;
            samples[i * 2 + 1] = s;
        }

        return samples;
    }

    [Fact]
    public void AudioFramePacket_PooledLifecycle_ReturnsBufferOnce_AndGuardsAgainstUseAfterDispose()
    {
        var pool = new TrackingArrayPool();
        var source = new float[] { 0.1f, -0.2f, 0.3f, -0.4f };

        var packet = AudioFramePacket.CreatePooled(source, timestampMs: 120, isDiscontinuity: false, pool);

        Assert.Equal(1, pool.RentCount);
        Assert.Equal(0, pool.ReturnCount);
        Assert.Equal(4, packet.Length);
        Assert.Equal(120, packet.TimestampMs);
        Assert.False(packet.IsDiscontinuity);
        Assert.True(packet.IsPooled);
        Assert.Equal(source, packet.Samples.ToArray());

        packet.Dispose();
        packet.Dispose(); // Idempotent double-dispose must not double-return

        Assert.Equal(1, pool.ReturnCount);
        Assert.True(packet.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => _ = packet.Samples);
        Assert.Throws<ObjectDisposedException>(() => _ = packet.Samples16kMono);
    }

    [Fact]
    public async Task PublishPcm16AndFloat32Frames_Produces16kMonoPacketsOnChannelReader()
    {
        using var producer = new AudioCaptureChannelProducer(new AudioCaptureFormat(48_000, 2, 16_000));
        var pcmBytes = Create48kStereoPcm16SineBytes(frames: 960); // 20 ms -> 320 mono samples
        var floatSamples = Create48kStereoFloatSine(frames: 960);

        Assert.True(producer.PublishPcm16Frame(pcmBytes, timestampMs: 100));
        Assert.True(producer.PublishFloat32Frame(floatSamples, timestampMs: 120));
        producer.Complete();

        var received = new List<AudioFramePacket>();
        await foreach (var packet in producer.Reader.ReadAllAsync())
        {
            received.Add(packet);
        }

        Assert.Equal(2, received.Count);
        Assert.Equal(2, producer.PublishedFrameCount);
        Assert.Equal(0, producer.DroppedOrOverwrittenCount);
        Assert.Equal(0, producer.DiscontinuityCount);

        using (received[0])
        using (received[1])
        {
            Assert.Equal(320, received[0].Length);
            Assert.Equal(100, received[0].TimestampMs);
            Assert.False(received[0].IsDiscontinuity);

            Assert.Equal(320, received[1].Length);
            Assert.Equal(120, received[1].TimestampMs);
            Assert.False(received[1].IsDiscontinuity);
        }
    }

    [Fact]
    public async Task BoundedChannelDropOldest_NeverBlocks_TracksDrops_AndDisposesDroppedPooledBuffers()
    {
        var trackingPool = new TrackingArrayPool();
        const int capacity = 64;
        const int totalWrites = 100;

        using var producer = new AudioCaptureChannelProducer(
            format: new AudioCaptureFormat(48_000, 2, 16_000),
            capacity: capacity,
            arrayPool: trackingPool);

        var frameBytes = Create48kStereoPcm16SineBytes(frames: 960);

        for (var i = 0; i < totalWrites; i++)
        {
            Assert.True(producer.PublishPcm16Frame(frameBytes, timestampMs: i * 20L));
        }

        Assert.Equal(totalWrites, producer.PublishedFrameCount);
        Assert.Equal(totalWrites - capacity, producer.DroppedOrOverwrittenCount); // 36 dropped
        // Every dropped packet must have already returned its pooled buffer!
        Assert.Equal(totalWrites - capacity, trackingPool.ReturnCount);

        producer.Complete();

        var timestamps = new List<long>();
        await foreach (var packet in producer.Reader.ReadAllAsync())
        {
            using (packet)
            {
                timestamps.Add(packet.TimestampMs);
            }
        }

        Assert.Equal(capacity, timestamps.Count);
        // DropOldest keeps the latest 64 frames: indices 36..99 -> timestamps 720..1980
        Assert.Equal(36 * 20L, timestamps[0]);
        Assert.Equal(99 * 20L, timestamps[^1]);
        // All rented buffers returned once consumer disposes remaining 64 packets
        Assert.Equal(trackingPool.RentCount, trackingPool.ReturnCount);
    }

    [Fact]
    public async Task SeekTimestampJump_SetsDiscontinuityFlag_AndResetsResamplerWithoutCarryBleed()
    {
        using var producer = new AudioCaptureChannelProducer();

        // Feed 1 frame (non-multiple-of-3) of strong signal (+0.9f) to populate resampler carry buffer
        // preceded by 3 frames so timestamp baseline is established at t = 100
        var preSeek = new float[]
        {
            0.9f, 0.9f,
            0.9f, 0.9f,
            0.9f, 0.9f,
            0.9f, 0.9f // 4th frame left in carry!
        };
        Assert.True(producer.PublishFloat32Frame(preSeek, timestampMs: 100));

        // Now jump +2,000 ms (Seek) with 3 completely silent frames
        var postSeekSilence = new float[6];
        Assert.True(producer.PublishFloat32Frame(postSeekSilence, timestampMs: 2_100));
        producer.Complete();

        Assert.True(producer.Reader.TryRead(out var first));
        Assert.True(producer.Reader.TryRead(out var second));

        using (first)
        using (second)
        {
            Assert.False(first.IsDiscontinuity);
            Assert.True(second.IsDiscontinuity);
            Assert.Equal(2_100, second.TimestampMs);
            Assert.Equal(1, second.Length);
            // Because AudioResampler.Reset() ran on seek, the pre-seek 0.9f carry did NOT bleed into post-seek silence
            Assert.Equal(0.0f, second.Samples.Span[0], precision: 6);
        }

        Assert.Equal(1, producer.DiscontinuityCount);
    }

    [Fact]
    public async Task TriggerManualSeek_PublishesDiscontinuityMarker_AndResetsState()
    {
        using var producer = new AudioCaptureChannelProducer();
        var frame = Create48kStereoFloatSine(frames: 960);

        Assert.True(producer.PublishFloat32Frame(frame, timestampMs: 5_000));
        Assert.True(producer.TriggerManualSeek(timestampMs: 1_000));
        // Next audio frame after manual seek at 1020ms should NOT double-trigger rewind discontinuity
        Assert.True(producer.PublishFloat32Frame(frame, timestampMs: 1_020));
        producer.Complete();

        var packets = new List<AudioFramePacket>();
        await foreach (var packet in producer.Reader.ReadAllAsync())
        {
            packets.Add(packet);
        }

        Assert.Equal(3, packets.Count);
        using (packets[0])
        using (packets[1])
        using (packets[2])
        {
            Assert.False(packets[0].IsDiscontinuity);
            Assert.True(packets[1].IsDiscontinuity);
            Assert.Equal(0, packets[1].Length);
            Assert.Equal(1_000, packets[1].TimestampMs);
            Assert.False(packets[2].IsDiscontinuity);
            Assert.Equal(1_020, packets[2].TimestampMs);
        }

        Assert.Equal(1, producer.DiscontinuityCount);
    }

    [Fact]
    public void PublishAfterComplete_ReturnsFalse_AndDoesNotLeakPooledBuffers()
    {
        var trackingPool = new TrackingArrayPool();
        using var producer = new AudioCaptureChannelProducer(arrayPool: trackingPool);
        var frame = Create48kStereoPcm16SineBytes(frames: 960);

        producer.Complete();

        Assert.False(producer.PublishPcm16Frame(frame, timestampMs: 100));
        Assert.False(producer.TriggerManualSeek(timestampMs: 200));
        Assert.Equal(0, producer.PublishedFrameCount);
        Assert.Equal(trackingPool.RentCount, trackingPool.ReturnCount);
    }

    [Fact]
    public async Task ConcurrentWritersAndManualSeeks_MaintainPoolIntegrityWithoutExceptions()
    {
        var trackingPool = new TrackingArrayPool();
        using var producer = new AudioCaptureChannelProducer(capacity: 32, arrayPool: trackingPool);
        var frameBytes = Create48kStereoPcm16SineBytes(frames: 960);

        var writer1 = Task.Run(() =>
        {
            for (var i = 0; i < 80; i++)
            {
                producer.PublishPcm16Frame(frameBytes, i * 20L);
            }
        });

        var writer2 = Task.Run(() =>
        {
            for (var i = 0; i < 20; i++)
            {
                producer.TriggerManualSeek(i * 1_000L);
            }
        });

        await Task.WhenAll(writer1, writer2);
        producer.Complete();

        var drained = 0;
        await foreach (var packet in producer.Reader.ReadAllAsync())
        {
            using (packet)
            {
                drained++;
            }
        }

        Assert.Equal(producer.PublishedFrameCount, drained + producer.DroppedOrOverwrittenCount);
        Assert.Equal(trackingPool.RentCount, trackingPool.ReturnCount);
    }

    private sealed class TrackingArrayPool : ArrayPool<float>
    {
        private int _rentCount;
        private int _returnCount;

        public int RentCount => Volatile.Read(ref _rentCount);
        public int ReturnCount => Volatile.Read(ref _returnCount);

        public override float[] Rent(int minimumLength)
        {
            Interlocked.Increment(ref _rentCount);
            return ArrayPool<float>.Shared.Rent(minimumLength);
        }

        public override void Return(float[] array, bool clearArray = false)
        {
            Interlocked.Increment(ref _returnCount);
            ArrayPool<float>.Shared.Return(array, clearArray);
        }
    }
}
