using System.Buffers;
using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace GalaxyLiveSubtitle.Core.Audio;

/// <summary>
/// Non-blocking bounded channel audio producer that converts captured PCM16/Float32 frames into 16 kHz mono
/// <see cref="AudioFramePacket"/> instances with Seek discontinuity tagging and DropOldest backpressure.
/// </summary>
public sealed class AudioCaptureChannelProducer : IDisposable
{
    public const int DefaultCapacity = 64;

    private readonly Channel<AudioFramePacket> _channel;
    private readonly AudioResampler _resampler;
    private readonly SeekDiscontinuityDetector _seekDetector;
    private readonly MicrophoneAutoGain? _microphoneAutoGain;
    private readonly ArrayPool<float> _arrayPool;
    private readonly Lock _syncLock = new();

    private long _publishedFrameCount;
    private long _droppedOrOverwrittenCount;
    private long _discontinuityCount;
    private bool _isCompleted;
    private int _disposed;

    public AudioCaptureChannelProducer(
        AudioCaptureFormat? format = null,
        int capacity = DefaultCapacity,
        SeekDetectorOptions? seekDetectorOptions = null,
        AudioResampler? resampler = null,
        SeekDiscontinuityDetector? seekDetector = null,
        ArrayPool<float>? arrayPool = null,
        MicrophoneAutoGain? microphoneAutoGain = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);

        Format = format ?? new AudioCaptureFormat();
        Format.Validate();

        Capacity = capacity;
        _resampler = resampler ?? new AudioResampler(Format.TargetSampleRateHz);
        _seekDetector = seekDetector ?? new SeekDiscontinuityDetector(seekDetectorOptions);
        _microphoneAutoGain = microphoneAutoGain;
        _arrayPool = arrayPool ?? ArrayPool<float>.Shared;

        var options = new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        };

        _channel = Channel.CreateBounded<AudioFramePacket>(options, OnPacketDropped);
    }

    public AudioCaptureFormat Format { get; }

    public int Capacity { get; }

    public ChannelReader<AudioFramePacket> Reader => _channel.Reader;

    public long PublishedFrameCount => Volatile.Read(ref _publishedFrameCount);

    public long DroppedOrOverwrittenCount => Volatile.Read(ref _droppedOrOverwrittenCount);

    public long DiscontinuityCount => Volatile.Read(ref _discontinuityCount);

    public bool PublishPcm16Frame(ReadOnlySpan<byte> pcm16Bytes, long timestampMs)
    {
        if (pcm16Bytes.IsEmpty)
        {
            return false;
        }

        var bytesPerFrame = sizeof(short) * Format.Channels;
        if (pcm16Bytes.Length % bytesPerFrame != 0)
        {
            throw new ArgumentException(
                $"PCM16 byte buffer length ({pcm16Bytes.Length}) must be a multiple of frame size ({bytesPerFrame} bytes).",
                nameof(pcm16Bytes));
        }

        if (BitConverter.IsLittleEndian)
        {
            return PublishPcm16Frame(MemoryMarshal.Cast<byte, short>(pcm16Bytes), timestampMs);
        }

        var sourceFrames = pcm16Bytes.Length / bytesPerFrame;
        return PublishCore(
            sourceFrames,
            timestampMs,
            pcm16Bytes,
            static (resampler, input, rate, channels, dest) =>
                resampler.DownsamplePcm16To16kMono(input, rate, channels, dest));
    }

    public bool PublishPcm16Frame(ReadOnlySpan<short> pcm16Samples, long timestampMs)
    {
        if (pcm16Samples.IsEmpty)
        {
            return false;
        }

        if (pcm16Samples.Length % Format.Channels != 0)
        {
            throw new ArgumentException(
                $"PCM16 sample length ({pcm16Samples.Length}) must be a multiple of channel count ({Format.Channels}).",
                nameof(pcm16Samples));
        }

        var sourceFrames = pcm16Samples.Length / Format.Channels;
        return PublishCore(
            sourceFrames,
            timestampMs,
            pcm16Samples,
            static (resampler, input, rate, channels, dest) =>
                resampler.DownsamplePcm16To16kMono(input, rate, channels, dest));
    }

    public bool PublishFloat32Frame(ReadOnlySpan<float> floatSamples, long timestampMs)
    {
        if (floatSamples.IsEmpty)
        {
            return false;
        }

        if (floatSamples.Length % Format.Channels != 0)
        {
            throw new ArgumentException(
                $"Float32 sample length ({floatSamples.Length}) must be a multiple of channel count ({Format.Channels}).",
                nameof(floatSamples));
        }

        var sourceFrames = floatSamples.Length / Format.Channels;
        return PublishCore(
            sourceFrames,
            timestampMs,
            floatSamples,
            static (resampler, input, rate, channels, dest) =>
                resampler.DownsampleFloat32To16kMono(input, rate, channels, dest));
    }

    public bool TriggerManualSeek(long timestampMs)
    {
        lock (_syncLock)
        {
            if (_isCompleted || Volatile.Read(ref _disposed) != 0)
            {
                return false;
            }

            _resampler.Reset();
            _seekDetector.Reset();
            _microphoneAutoGain?.Reset();

            var marker = AudioFramePacket.CreateDiscontinuityMarker(timestampMs);
            if (!_channel.Writer.TryWrite(marker))
            {
                marker.Dispose();
                return false;
            }

            Interlocked.Increment(ref _discontinuityCount);
            Interlocked.Increment(ref _publishedFrameCount);
            return true;
        }
    }

    public void Complete(Exception? error = null)
    {
        lock (_syncLock)
        {
            _isCompleted = true;
            _channel.Writer.TryComplete(error);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Complete();

        while (_channel.Reader.TryRead(out var leftover))
        {
            leftover.Dispose();
        }
    }

    private delegate int DownsampleSpanAction<T>(
        AudioResampler resampler,
        ReadOnlySpan<T> input,
        int sourceSampleRateHz,
        int sourceChannels,
        Span<float> destination);

    private bool PublishCore<T>(
        int sourceFrames,
        long timestampMs,
        ReadOnlySpan<T> input,
        DownsampleSpanAction<T> downsample)
    {
        lock (_syncLock)
        {
            if (_isCompleted || Volatile.Read(ref _disposed) != 0)
            {
                return false;
            }

            var isTimestampJump = _seekDetector.IsTimestampDiscontinuity(timestampMs);
            if (isTimestampJump)
            {
                // Reset resampler before resampling so pre-seek filter tail never contaminates post-seek audio.
                _resampler.Reset();
            }

            var maxOutputSamples = _resampler.ComputeMaxOutputSampleCount(sourceFrames, Format.SampleRateHz);
            if (maxOutputSamples <= 0)
            {
                return false;
            }

            var rentedBuffer = _arrayPool.Rent(maxOutputSamples);
            int written;
            try
            {
                written = downsample(_resampler, input, Format.SampleRateHz, Format.Channels, rentedBuffer);
            }
            catch
            {
                _arrayPool.Return(rentedBuffer);
                throw;
            }

            if (written == 0)
            {
                _arrayPool.Return(rentedBuffer);
                return false;
            }

            if (_microphoneAutoGain is not null)
            {
                _microphoneAutoGain.ProcessInPlace(rentedBuffer.AsSpan(0, written));
            }

            var isDiscontinuity = _seekDetector.EvaluateFrame(rentedBuffer.AsSpan(0, written), timestampMs);
            if (isDiscontinuity)
            {
                if (!isTimestampJump)
                {
                    _resampler.Reset();
                }

                _microphoneAutoGain?.Reset();
                Interlocked.Increment(ref _discontinuityCount);
            }

            var packet = AudioFramePacket.CreateFromPooledBuffer(
                rentedBuffer,
                written,
                timestampMs,
                isDiscontinuity,
                _arrayPool);

            if (!_channel.Writer.TryWrite(packet))
            {
                packet.Dispose();
                return false;
            }

            Interlocked.Increment(ref _publishedFrameCount);
            return true;
        }
    }

    private void OnPacketDropped(AudioFramePacket droppedPacket)
    {
        Interlocked.Increment(ref _droppedOrOverwrittenCount);
        droppedPacket.Dispose();
    }
}
