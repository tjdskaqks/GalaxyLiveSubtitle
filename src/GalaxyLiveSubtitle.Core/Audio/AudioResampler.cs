using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace GalaxyLiveSubtitle.Core.Audio;

/// <summary>
/// Real-time streaming audio resampler converting multi-channel PCM16 / Float32 frames into 16 kHz mono float32.
/// Applies a 3-tap anti-aliasing low-pass FIR filter (<c>[0.25, 0.5, 0.25]</c>) for exact 3:1 decimation
/// (48 kHz -&gt; 16 kHz) and stateful fractional linear interpolation for arbitrary rates (e.g., 44.1 kHz -&gt; 16 kHz).
/// </summary>
public sealed class AudioResampler
{
    private const float Pcm16Scale = 1.0f / 32_768.0f;

    // 3:1 decimation leftover carry buffer (max 2 samples) for chunk-boundary continuity
    private float _carry0;
    private float _carry1;
    private int _carryCount;

    // Stateful fractional linear interpolation carry for non-3:1 ratios
    private double _fractionalPosition;
    private float _previousMonoSample;
    private bool _hasPreviousSample;
    private int _lastSourceSampleRateHz;

    public AudioResampler(int targetSampleRateHz = 16_000)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetSampleRateHz);
        TargetSampleRateHz = targetSampleRateHz;
    }

    public int TargetSampleRateHz { get; }

    public void Reset()
    {
        _carry0 = 0.0f;
        _carry1 = 0.0f;
        _carryCount = 0;
        _fractionalPosition = 0.0;
        _previousMonoSample = 0.0f;
        _hasPreviousSample = false;
        _lastSourceSampleRateHz = 0;
    }

    public int ComputeMaxOutputSampleCount(int sourceFrameCount, int sourceSampleRateHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sourceFrameCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceSampleRateHz);

        if (sourceFrameCount == 0)
        {
            return 0;
        }

        if (sourceSampleRateHz == TargetSampleRateHz)
        {
            return sourceFrameCount;
        }

        if (sourceSampleRateHz == TargetSampleRateHz * 3)
        {
            return (sourceFrameCount + 2) / 3;
        }

        return (int)Math.Ceiling((sourceFrameCount + 1.0) * TargetSampleRateHz / sourceSampleRateHz) + 1;
    }

    public int DownsamplePcm16To16kMono(
        ReadOnlySpan<byte> pcm16LittleEndian,
        int sourceSampleRateHz,
        int sourceChannels,
        Span<float> destination)
    {
        ValidateRatesAndChannels(sourceSampleRateHz, sourceChannels);

        var bytesPerFrame = sizeof(short) * sourceChannels;
        if (pcm16LittleEndian.Length % bytesPerFrame != 0)
        {
            throw new ArgumentException(
                $"PCM16 byte buffer length ({pcm16LittleEndian.Length}) must be a multiple of frame size ({bytesPerFrame} bytes).",
                nameof(pcm16LittleEndian));
        }

        var sourceFrames = pcm16LittleEndian.Length / bytesPerFrame;
        if (sourceFrames == 0)
        {
            return 0;
        }

        EnsureSampleRateContinuity(sourceSampleRateHz);
        var reader = new Pcm16ByteMonoReader(pcm16LittleEndian, sourceChannels);
        return ResampleCore(reader, sourceFrames, sourceSampleRateHz, destination);
    }

    public int DownsamplePcm16To16kMono(
        ReadOnlySpan<short> pcm16Samples,
        int sourceSampleRateHz,
        int sourceChannels,
        Span<float> destination)
    {
        ValidateRatesAndChannels(sourceSampleRateHz, sourceChannels);

        if (pcm16Samples.Length % sourceChannels != 0)
        {
            throw new ArgumentException(
                $"PCM16 sample length ({pcm16Samples.Length}) must be a multiple of channel count ({sourceChannels}).",
                nameof(pcm16Samples));
        }

        var sourceFrames = pcm16Samples.Length / sourceChannels;
        if (sourceFrames == 0)
        {
            return 0;
        }

        EnsureSampleRateContinuity(sourceSampleRateHz);
        var reader = new Pcm16ShortMonoReader(pcm16Samples, sourceChannels);
        return ResampleCore(reader, sourceFrames, sourceSampleRateHz, destination);
    }

    public int DownsampleFloat32To16kMono(
        ReadOnlySpan<float> floatSamples,
        int sourceSampleRateHz,
        int sourceChannels,
        Span<float> destination)
    {
        ValidateRatesAndChannels(sourceSampleRateHz, sourceChannels);

        if (floatSamples.Length % sourceChannels != 0)
        {
            throw new ArgumentException(
                $"Float32 sample length ({floatSamples.Length}) must be a multiple of channel count ({sourceChannels}).",
                nameof(floatSamples));
        }

        var sourceFrames = floatSamples.Length / sourceChannels;
        if (sourceFrames == 0)
        {
            return 0;
        }

        EnsureSampleRateContinuity(sourceSampleRateHz);
        var reader = new Float32MonoReader(floatSamples, sourceChannels);
        return ResampleCore(reader, sourceFrames, sourceSampleRateHz, destination);
    }

    public float[] ResamplePcm16To16kMono(
        ReadOnlySpan<byte> pcm16LittleEndian,
        int sourceSampleRateHz,
        int sourceChannels)
    {
        ValidateRatesAndChannels(sourceSampleRateHz, sourceChannels);
        var bytesPerFrame = sizeof(short) * sourceChannels;
        if (pcm16LittleEndian.Length % bytesPerFrame != 0)
        {
            throw new ArgumentException(
                $"PCM16 byte buffer length ({pcm16LittleEndian.Length}) must be a multiple of frame size ({bytesPerFrame} bytes).",
                nameof(pcm16LittleEndian));
        }

        var sourceFrames = pcm16LittleEndian.Length / bytesPerFrame;
        if (sourceFrames == 0)
        {
            return [];
        }

        var buffer = new float[ComputeMaxOutputSampleCount(sourceFrames, sourceSampleRateHz)];
        var written = DownsamplePcm16To16kMono(pcm16LittleEndian, sourceSampleRateHz, sourceChannels, buffer);
        return TrimExact(buffer, written);
    }

    public float[] ResamplePcm16To16kMono(
        ReadOnlySpan<short> pcm16Samples,
        int sourceSampleRateHz,
        int sourceChannels)
    {
        ValidateRatesAndChannels(sourceSampleRateHz, sourceChannels);
        if (pcm16Samples.Length % sourceChannels != 0)
        {
            throw new ArgumentException(
                $"PCM16 sample length ({pcm16Samples.Length}) must be a multiple of channel count ({sourceChannels}).",
                nameof(pcm16Samples));
        }

        var sourceFrames = pcm16Samples.Length / sourceChannels;
        if (sourceFrames == 0)
        {
            return [];
        }

        var buffer = new float[ComputeMaxOutputSampleCount(sourceFrames, sourceSampleRateHz)];
        var written = DownsamplePcm16To16kMono(pcm16Samples, sourceSampleRateHz, sourceChannels, buffer);
        return TrimExact(buffer, written);
    }

    public float[] ResampleFloat32To16kMono(
        ReadOnlySpan<float> floatSamples,
        int sourceSampleRateHz,
        int sourceChannels)
    {
        ValidateRatesAndChannels(sourceSampleRateHz, sourceChannels);
        if (floatSamples.Length % sourceChannels != 0)
        {
            throw new ArgumentException(
                $"Float32 sample length ({floatSamples.Length}) must be a multiple of channel count ({sourceChannels}).",
                nameof(floatSamples));
        }

        var sourceFrames = floatSamples.Length / sourceChannels;
        if (sourceFrames == 0)
        {
            return [];
        }

        var buffer = new float[ComputeMaxOutputSampleCount(sourceFrames, sourceSampleRateHz)];
        var written = DownsampleFloat32To16kMono(floatSamples, sourceSampleRateHz, sourceChannels, buffer);
        return TrimExact(buffer, written);
    }

    private void EnsureSampleRateContinuity(int sourceSampleRateHz)
    {
        if (_lastSourceSampleRateHz != 0 && _lastSourceSampleRateHz != sourceSampleRateHz)
        {
            Reset();
        }

        _lastSourceSampleRateHz = sourceSampleRateHz;
    }

    private int ResampleCore<TReader>(
        TReader reader,
        int sourceFrames,
        int sourceSampleRateHz,
        Span<float> destination)
        where TReader : struct, IMonoFrameReader, allows ref struct
    {
        if (sourceSampleRateHz == TargetSampleRateHz)
        {
            return CopyMonoPassThrough(reader, sourceFrames, destination);
        }

        return sourceSampleRateHz == TargetSampleRateHz * 3
            ? Decimate3To1WithFir(reader, sourceFrames, destination)
            : ResampleLinearFractional(reader, sourceFrames, sourceSampleRateHz, destination);
    }

    private static int CopyMonoPassThrough<TReader>(
        TReader reader,
        int sourceFrames,
        Span<float> destination)
        where TReader : struct, IMonoFrameReader, allows ref struct
    {
        if (destination.Length < sourceFrames)
        {
            throw new ArgumentException(
                $"Destination buffer length ({destination.Length}) is smaller than required output samples ({sourceFrames}).",
                nameof(destination));
        }

        for (var i = 0; i < sourceFrames; i++)
        {
            destination[i] = ClampUnit(reader.ReadMono(i));
        }

        return sourceFrames;
    }

    private int Decimate3To1WithFir<TReader>(
        TReader reader,
        int sourceFrames,
        Span<float> destination)
        where TReader : struct, IMonoFrameReader, allows ref struct
    {
        var totalAvailable = _carryCount + sourceFrames;
        var outputCount = totalAvailable / 3;

        if (destination.Length < outputCount)
        {
            throw new ArgumentException(
                $"Destination buffer length ({destination.Length}) is smaller than required output samples ({outputCount}).",
                nameof(destination));
        }

        if (totalAvailable < 3)
        {
            for (var i = 0; i < sourceFrames; i++)
            {
                var sample = reader.ReadMono(i);
                if (_carryCount == 0)
                {
                    _carry0 = sample;
                }
                else
                {
                    _carry1 = sample;
                }

                _carryCount++;
            }

            return 0;
        }

        var srcIndex = 0;
        var outIndex = 0;

        if (_carryCount == 1)
        {
            var s0 = _carry0;
            var s1 = reader.ReadMono(0);
            var s2 = reader.ReadMono(1);
            destination[outIndex++] = ApplyFir3Tap(s0, s1, s2);
            srcIndex = 2;
        }
        else if (_carryCount == 2)
        {
            var s0 = _carry0;
            var s1 = _carry1;
            var s2 = reader.ReadMono(0);
            destination[outIndex++] = ApplyFir3Tap(s0, s1, s2);
            srcIndex = 1;
        }

        while (srcIndex + 2 < sourceFrames)
        {
            var s0 = reader.ReadMono(srcIndex);
            var s1 = reader.ReadMono(srcIndex + 1);
            var s2 = reader.ReadMono(srcIndex + 2);
            destination[outIndex++] = ApplyFir3Tap(s0, s1, s2);
            srcIndex += 3;
        }

        var remaining = sourceFrames - srcIndex;
        _carryCount = remaining;
        if (remaining >= 1)
        {
            _carry0 = reader.ReadMono(srcIndex);
        }

        if (remaining == 2)
        {
            _carry1 = reader.ReadMono(srcIndex + 1);
        }

        return outIndex;
    }

    private int ResampleLinearFractional<TReader>(
        TReader reader,
        int sourceFrames,
        int sourceSampleRateHz,
        Span<float> destination)
        where TReader : struct, IMonoFrameReader, allows ref struct
    {
        var step = (double)sourceSampleRateHz / TargetSampleRateHz;
        var pos = _fractionalPosition;
        var outIndex = 0;
        var lastIndex = sourceFrames - 1;

        while (pos <= lastIndex)
        {
            if (outIndex >= destination.Length)
            {
                throw new ArgumentException(
                    $"Destination buffer length ({destination.Length}) is too small for resampled output.",
                    nameof(destination));
            }

            float sample;
            if (pos < 0.0)
            {
                var s0 = _hasPreviousSample ? _previousMonoSample : reader.ReadMono(0);
                var s1 = reader.ReadMono(0);
                var frac = (float)(pos + 1.0);
                sample = s0 + ((s1 - s0) * frac);
            }
            else
            {
                var idx0 = (int)pos;
                if (idx0 >= lastIndex)
                {
                    sample = reader.ReadMono(lastIndex);
                }
                else
                {
                    var s0 = reader.ReadMono(idx0);
                    var s1 = reader.ReadMono(idx0 + 1);
                    var frac = (float)(pos - idx0);
                    sample = s0 + ((s1 - s0) * frac);
                }
            }

            destination[outIndex++] = ClampUnit(sample);
            pos += step;
        }

        _previousMonoSample = reader.ReadMono(lastIndex);
        _hasPreviousSample = true;
        _fractionalPosition = pos - sourceFrames;

        return outIndex;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float ApplyFir3Tap(float s0, float s1, float s2)
    {
        return ClampUnit(0.25f * s0 + 0.5f * s1 + 0.25f * s2);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float ClampUnit(float value)
    {
        return float.IsNaN(value) ? 0.0f : Math.Clamp(value, -1.0f, 1.0f);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float SanitizeInput(float value)
    {
        return float.IsNaN(value) ? 0.0f : value;
    }

    private static float[] TrimExact(float[] buffer, int written)
    {
        if (written == 0)
        {
            return [];
        }

        if (written == buffer.Length)
        {
            return buffer;
        }

        var trimmed = new float[written];
        buffer.AsSpan(0, written).CopyTo(trimmed);
        return trimmed;
    }

    private static void ValidateRatesAndChannels(int sourceSampleRateHz, int sourceChannels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceSampleRateHz);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceChannels);
    }

    private interface IMonoFrameReader
    {
        float ReadMono(int frameIndex);
    }

    private readonly ref struct Pcm16ByteMonoReader(ReadOnlySpan<byte> bytes, int channels) : IMonoFrameReader
    {
        private readonly ReadOnlySpan<byte> _bytes = bytes;
        private readonly int _channels = channels;
        private readonly float _invChannels = 1.0f / channels;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float ReadMono(int frameIndex)
        {
            var baseByteOffset = frameIndex * _channels * sizeof(short);
            if (_channels == 1)
            {
                return BinaryPrimitives.ReadInt16LittleEndian(_bytes.Slice(baseByteOffset, 2)) * Pcm16Scale;
            }

            if (_channels == 2)
            {
                var left = BinaryPrimitives.ReadInt16LittleEndian(_bytes.Slice(baseByteOffset, 2)) * Pcm16Scale;
                var right = BinaryPrimitives.ReadInt16LittleEndian(_bytes.Slice(baseByteOffset + 2, 2)) * Pcm16Scale;
                return (left + right) * 0.5f;
            }

            var sum = 0.0f;
            for (var ch = 0; ch < _channels; ch++)
            {
                sum += BinaryPrimitives.ReadInt16LittleEndian(_bytes.Slice(baseByteOffset + (ch * 2), 2)) * Pcm16Scale;
            }

            return sum * _invChannels;
        }
    }

    private readonly ref struct Pcm16ShortMonoReader(ReadOnlySpan<short> samples, int channels) : IMonoFrameReader
    {
        private readonly ReadOnlySpan<short> _samples = samples;
        private readonly int _channels = channels;
        private readonly float _invChannels = 1.0f / channels;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float ReadMono(int frameIndex)
        {
            var baseOffset = frameIndex * _channels;
            if (_channels == 1)
            {
                return _samples[baseOffset] * Pcm16Scale;
            }

            if (_channels == 2)
            {
                return ((_samples[baseOffset] * Pcm16Scale) + (_samples[baseOffset + 1] * Pcm16Scale)) * 0.5f;
            }

            var sum = 0.0f;
            for (var ch = 0; ch < _channels; ch++)
            {
                sum += _samples[baseOffset + ch] * Pcm16Scale;
            }

            return sum * _invChannels;
        }
    }

    private readonly ref struct Float32MonoReader(ReadOnlySpan<float> samples, int channels) : IMonoFrameReader
    {
        private readonly ReadOnlySpan<float> _samples = samples;
        private readonly int _channels = channels;
        private readonly float _invChannels = 1.0f / channels;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float ReadMono(int frameIndex)
        {
            var baseOffset = frameIndex * _channels;
            if (_channels == 1)
            {
                return SanitizeInput(_samples[baseOffset]);
            }

            if (_channels == 2)
            {
                return (SanitizeInput(_samples[baseOffset]) + SanitizeInput(_samples[baseOffset + 1])) * 0.5f;
            }

            var sum = 0.0f;
            for (var ch = 0; ch < _channels; ch++)
            {
                sum += SanitizeInput(_samples[baseOffset + ch]);
            }

            return sum * _invChannels;
        }
    }
}
