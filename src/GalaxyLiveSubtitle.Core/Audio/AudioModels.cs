using System.Buffers;

namespace GalaxyLiveSubtitle.Core.Audio;

public sealed record AudioCaptureFormat(
    int SampleRateHz = 48_000,
    int Channels = 2,
    int TargetSampleRateHz = 16_000)
{
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(SampleRateHz);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Channels);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(TargetSampleRateHz);
    }
}

/// <summary>
/// Represents a single 16 kHz mono float32 audio frame packet flowing from capture to the inference pipeline.
/// Supports both <see cref="ArrayPool{T}"/>-backed zero-GC pooled ownership and standalone owned arrays,
/// with atomic single-return disposal and post-dispose access guards to prevent use-after-return bugs.
/// </summary>
public sealed class AudioFramePacket : IDisposable
{
    private float[] _buffer;
    private ArrayPool<float>? _pool;
    private int _disposed;

    public AudioFramePacket(float[] samples16kMono, int length, long timestampMs, bool isDiscontinuity)
        : this(samples16kMono, length, timestampMs, isDiscontinuity, pool: null)
    {
    }

    private AudioFramePacket(
        float[] buffer,
        int length,
        long timestampMs,
        bool isDiscontinuity,
        ArrayPool<float>? pool)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if ((uint)length > (uint)buffer.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(length), length, $"Length must be between 0 and buffer length ({buffer.Length}).");
        }

        _buffer = buffer;
        _pool = pool;
        Length = length;
        TimestampMs = timestampMs;
        IsDiscontinuity = isDiscontinuity;
        IsPooled = pool is not null;
    }

    public int Length { get; }

    public long TimestampMs { get; }

    public bool IsDiscontinuity { get; }

    public bool IsPooled { get; }

    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    /// <summary>
    /// Backing float array (its length may exceed <see cref="Length"/> when pooled).
    /// Throws <see cref="ObjectDisposedException"/> if accessed after disposal.
    /// </summary>
    public float[] Samples16kMono
    {
        get
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            return _buffer;
        }
    }

    /// <summary>
    /// Safe read-only slice covering exactly <c>[0..Length]</c>.
    /// Throws <see cref="ObjectDisposedException"/> if accessed after disposal.
    /// </summary>
    public ReadOnlyMemory<float> Samples
    {
        get
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            return _buffer.AsMemory(0, Length);
        }
    }

    /// <summary>
    /// Safe read-only span covering exactly <c>[0..Length]</c>.
    /// Throws <see cref="ObjectDisposedException"/> if accessed after disposal.
    /// </summary>
    public ReadOnlySpan<float> Span
    {
        get
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            return _buffer.AsSpan(0, Length);
        }
    }

    public static AudioFramePacket CreatePooled(
        ReadOnlySpan<float> samples16kMono,
        long timestampMs,
        bool isDiscontinuity,
        ArrayPool<float>? pool = null)
    {
        if (samples16kMono.IsEmpty)
        {
            return new AudioFramePacket([], 0, timestampMs, isDiscontinuity, pool: null);
        }

        var targetPool = pool ?? ArrayPool<float>.Shared;
        var rented = targetPool.Rent(samples16kMono.Length);
        samples16kMono.CopyTo(rented);
        return new AudioFramePacket(rented, samples16kMono.Length, timestampMs, isDiscontinuity, targetPool);
    }

    internal static AudioFramePacket CreateFromPooledBuffer(
        float[] rentedBuffer,
        int length,
        long timestampMs,
        bool isDiscontinuity,
        ArrayPool<float> pool)
    {
        return new AudioFramePacket(rentedBuffer, length, timestampMs, isDiscontinuity, pool);
    }

    public static AudioFramePacket CreateDiscontinuityMarker(long timestampMs)
    {
        return new AudioFramePacket([], 0, timestampMs, isDiscontinuity: true, pool: null);
    }

    public float[] CopyToOwnedArray()
    {
        var span = Span;
        if (span.IsEmpty)
        {
            return [];
        }

        var copy = new float[span.Length];
        span.CopyTo(copy);
        return copy;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        var pool = Interlocked.Exchange(ref _pool, null);
        var buffer = Interlocked.Exchange(ref _buffer, []);
        if (pool is not null && buffer.Length > 0)
        {
            pool.Return(buffer);
        }
    }
}
