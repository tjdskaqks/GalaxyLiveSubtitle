using System.Buffers.Binary;
using System.Numerics.Tensors;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using CommunityToolkit.HighPerformance.Buffers;

namespace GalaxyLiveSubtitle.Core.Audio;

/// <summary>
/// Real-time streaming audio resampler converting multi-channel PCM16 / Float32 frames into 16 kHz mono float32.
/// Uses <see cref="Vector128"/> / <see cref="Vector256"/> SIMD (ARM64 NEON <c>SADDLP</c>/<c>SSHLL</c>/<c>SCVTF</c>
/// and x64 SSE2/AVX2 <c>PMADDWD</c>/<c>CVTDQ2PS</c>) for PCM16/Float32 normalization and stereo mixdown,
/// a SIMD-vectorized 3-tap anti-aliasing FIR filter (<c>[0.25, 0.5, 0.25]</c>) for exact 3:1 decimation
/// (48 kHz -&gt; 16 kHz), and <see cref="TensorPrimitives"/> for vectorized output clamping.
/// </summary>
public sealed class AudioResampler
{
    private const float Pcm16Scale = 1.0f / 32_768.0f;
    private const float HalfPcm16Scale = Pcm16Scale * 0.5f;
    private const int StackStagingLimit = 1_024;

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

        if (pcm16LittleEndian.IsEmpty)
        {
            return 0;
        }

        if (BitConverter.IsLittleEndian)
        {
            return DownsamplePcm16To16kMono(
                MemoryMarshal.Cast<byte, short>(pcm16LittleEndian),
                sourceSampleRateHz,
                sourceChannels,
                destination);
        }

        var sampleCount = pcm16LittleEndian.Length / sizeof(short);
        using var swapped = SpanOwner<short>.Allocate(sampleCount);
        var swappedSpan = swapped.Span;
        for (var i = 0; i < sampleCount; i++)
        {
            swappedSpan[i] = BinaryPrimitives.ReadInt16LittleEndian(pcm16LittleEndian.Slice(i * sizeof(short), sizeof(short)));
        }

        return DownsamplePcm16To16kMono(swappedSpan, sourceSampleRateHz, sourceChannels, destination);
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

        if (sourceFrames <= StackStagingLimit)
        {
            Span<float> stackMono = stackalloc float[sourceFrames];
            ConvertPcm16ToMonoFloatSimd(pcm16Samples, sourceChannels, stackMono);
            return ResampleMonoSpan(stackMono, sourceSampleRateHz, destination, needsSanitizeAndClamp: false);
        }

        using var monoOwner = SpanOwner<float>.Allocate(sourceFrames);
        var monoSpan = monoOwner.Span;
        ConvertPcm16ToMonoFloatSimd(pcm16Samples, sourceChannels, monoSpan);
        return ResampleMonoSpan(monoSpan, sourceSampleRateHz, destination, needsSanitizeAndClamp: false);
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

        if (sourceChannels == 1 && float.IsFinite(TensorPrimitives.Sum(floatSamples)))
        {
            return ResampleMonoSpan(floatSamples, sourceSampleRateHz, destination, needsSanitizeAndClamp: true);
        }

        if (sourceFrames <= StackStagingLimit)
        {
            Span<float> stackMono = stackalloc float[sourceFrames];
            ConvertFloat32ToMonoSimd(floatSamples, sourceChannels, stackMono);
            return ResampleMonoSpan(stackMono, sourceSampleRateHz, destination, needsSanitizeAndClamp: true);
        }

        using var monoOwner = SpanOwner<float>.Allocate(sourceFrames);
        var monoSpan = monoOwner.Span;
        ConvertFloat32ToMonoSimd(floatSamples, sourceChannels, monoSpan);
        return ResampleMonoSpan(monoSpan, sourceSampleRateHz, destination, needsSanitizeAndClamp: true);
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

        using var scratch = SpanOwner<float>.Allocate(ComputeMaxOutputSampleCount(sourceFrames, sourceSampleRateHz));
        var written = DownsamplePcm16To16kMono(pcm16LittleEndian, sourceSampleRateHz, sourceChannels, scratch.Span);
        return written == 0 ? [] : scratch.Span[..written].ToArray();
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

        using var scratch = SpanOwner<float>.Allocate(ComputeMaxOutputSampleCount(sourceFrames, sourceSampleRateHz));
        var written = DownsamplePcm16To16kMono(pcm16Samples, sourceSampleRateHz, sourceChannels, scratch.Span);
        return written == 0 ? [] : scratch.Span[..written].ToArray();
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

        using var scratch = SpanOwner<float>.Allocate(ComputeMaxOutputSampleCount(sourceFrames, sourceSampleRateHz));
        var written = DownsampleFloat32To16kMono(floatSamples, sourceSampleRateHz, sourceChannels, scratch.Span);
        return written == 0 ? [] : scratch.Span[..written].ToArray();
    }

    private void EnsureSampleRateContinuity(int sourceSampleRateHz)
    {
        if (_lastSourceSampleRateHz != 0 && _lastSourceSampleRateHz != sourceSampleRateHz)
        {
            Reset();
        }

        _lastSourceSampleRateHz = sourceSampleRateHz;
    }

    private int ResampleMonoSpan(
        ReadOnlySpan<float> mono,
        int sourceSampleRateHz,
        Span<float> destination,
        bool needsSanitizeAndClamp)
    {
        int written;
        if (sourceSampleRateHz == TargetSampleRateHz)
        {
            written = CopyMonoPassThrough(mono, destination);
        }
        else if (sourceSampleRateHz == TargetSampleRateHz * 3)
        {
            written = Decimate3To1WithFir(mono, destination);
        }
        else
        {
            written = ResampleLinearFractional(mono, sourceSampleRateHz, destination);
        }

        if (needsSanitizeAndClamp && written > 0)
        {
            SanitizeAndClampOutput(destination[..written]);
        }

        return written;
    }

    private static int CopyMonoPassThrough(ReadOnlySpan<float> mono, Span<float> destination)
    {
        if (destination.Length < mono.Length)
        {
            throw new ArgumentException(
                $"Destination buffer length ({destination.Length}) is smaller than required output samples ({mono.Length}).",
                nameof(destination));
        }

        mono.CopyTo(destination);
        return mono.Length;
    }

    private int Decimate3To1WithFir(ReadOnlySpan<float> mono, Span<float> destination)
    {
        var sourceFrames = mono.Length;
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
                if (_carryCount == 0)
                {
                    _carry0 = mono[i];
                }
                else
                {
                    _carry1 = mono[i];
                }

                _carryCount++;
            }

            return 0;
        }

        ref var srcRef = ref MemoryMarshal.GetReference(mono);
        ref var dstRef = ref MemoryMarshal.GetReference(destination);
        var srcIndex = 0;
        var outIndex = 0;

        if (_carryCount == 1)
        {
            Unsafe.Add(ref dstRef, outIndex++) = ApplyFir3Tap(_carry0, srcRef, Unsafe.Add(ref srcRef, 1));
            srcIndex = 2;
        }
        else if (_carryCount == 2)
        {
            Unsafe.Add(ref dstRef, outIndex++) = ApplyFir3Tap(_carry0, _carry1, srcRef);
            srcIndex = 1;
        }

        if (Sse.IsSupported)
        {
            var vQuarter = Vector128.Create(0.25f);
            var vHalf = Vector128.Create(0.5f);
            var simdLimit = sourceFrames - 11;
            while (srcIndex < simdLimit)
            {
                var v0 = Vector128.LoadUnsafe(ref srcRef, (nuint)srcIndex);       // [a0, b0, c0, a1]
                var v1 = Vector128.LoadUnsafe(ref srcRef, (nuint)(srcIndex + 4)); // [b1, c1, a2, b2]
                var v2 = Vector128.LoadUnsafe(ref srcRef, (nuint)(srcIndex + 8)); // [c2, a3, b3, c3]

                var hiA = Sse.Shuffle(v1, v2, 0b_01_01_10_10);                    // [a2, a2, a3, a3]
                var vecA = Sse.Shuffle(v0, hiA, 0b_10_00_11_00);                  // [a0, a1, a2, a3]

                var loB = Sse.Shuffle(v0, v1, 0b_00_00_01_01);                    // [b0, b0, b1, b1]
                var hiB = Sse.Shuffle(v1, v2, 0b_10_10_11_11);                    // [b2, b2, b3, b3]
                var vecB = Sse.Shuffle(loB, hiB, 0b_10_00_10_00);                 // [b0, b1, b2, b3]

                var loC = Sse.Shuffle(v0, v1, 0b_01_01_10_10);                    // [c0, c0, c1, c1]
                var vecC = Sse.Shuffle(loC, v2, 0b_11_00_10_00);                  // [c0, c1, c2, c3]

                var result = ((vecA + vecC) * vQuarter) + (vecB * vHalf);
                result.StoreUnsafe(ref dstRef, (nuint)outIndex);

                srcIndex += 12;
                outIndex += 4;
            }
        }
        else
        {
            var unrollLimit = sourceFrames - 11;
            while (srcIndex < unrollLimit)
            {
                ref var p = ref Unsafe.Add(ref srcRef, srcIndex);
                Unsafe.Add(ref dstRef, outIndex) = ApplyFir3Tap(p, Unsafe.Add(ref p, 1), Unsafe.Add(ref p, 2));
                Unsafe.Add(ref dstRef, outIndex + 1) = ApplyFir3Tap(Unsafe.Add(ref p, 3), Unsafe.Add(ref p, 4), Unsafe.Add(ref p, 5));
                Unsafe.Add(ref dstRef, outIndex + 2) = ApplyFir3Tap(Unsafe.Add(ref p, 6), Unsafe.Add(ref p, 7), Unsafe.Add(ref p, 8));
                Unsafe.Add(ref dstRef, outIndex + 3) = ApplyFir3Tap(Unsafe.Add(ref p, 9), Unsafe.Add(ref p, 10), Unsafe.Add(ref p, 11));
                srcIndex += 12;
                outIndex += 4;
            }
        }

        while (srcIndex + 2 < sourceFrames)
        {
            ref var p = ref Unsafe.Add(ref srcRef, srcIndex);
            Unsafe.Add(ref dstRef, outIndex++) = ApplyFir3Tap(p, Unsafe.Add(ref p, 1), Unsafe.Add(ref p, 2));
            srcIndex += 3;
        }

        var remaining = sourceFrames - srcIndex;
        _carryCount = remaining;
        if (remaining >= 1)
        {
            _carry0 = Unsafe.Add(ref srcRef, srcIndex);
        }

        if (remaining == 2)
        {
            _carry1 = Unsafe.Add(ref srcRef, srcIndex + 1);
        }

        return outIndex;
    }

    private int ResampleLinearFractional(
        ReadOnlySpan<float> mono,
        int sourceSampleRateHz,
        Span<float> destination)
    {
        var sourceFrames = mono.Length;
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
                var s0 = _hasPreviousSample ? _previousMonoSample : mono[0];
                var s1 = mono[0];
                sample = s0 + ((s1 - s0) * (float)(pos + 1.0));
            }
            else
            {
                var idx0 = (int)pos;
                if (idx0 >= lastIndex)
                {
                    sample = mono[lastIndex];
                }
                else
                {
                    var s0 = mono[idx0];
                    sample = s0 + ((mono[idx0 + 1] - s0) * (float)(pos - idx0));
                }
            }

            destination[outIndex++] = sample;
            pos += step;
        }

        _previousMonoSample = mono[lastIndex];
        _hasPreviousSample = true;
        _fractionalPosition = pos - sourceFrames;

        return outIndex;
    }

    private static void ConvertPcm16ToMonoFloatSimd(
        ReadOnlySpan<short> pcm16Samples,
        int channels,
        Span<float> monoDestination)
    {
        var frames = monoDestination.Length;
        ref var srcRef = ref MemoryMarshal.GetReference(pcm16Samples);
        ref var dstRef = ref MemoryMarshal.GetReference(monoDestination);
        var i = 0;

        if (channels == 1)
        {
            if (Vector128.IsHardwareAccelerated)
            {
                var vScale = Vector128.Create(Pcm16Scale);
                for (; i <= frames - 8; i += 8)
                {
                    var vShort = Vector128.LoadUnsafe(ref srcRef, (nuint)i);
                    var (lo, hi) = Vector128.Widen(vShort);
                    (Vector128.ConvertToSingle(lo) * vScale).StoreUnsafe(ref dstRef, (nuint)i);
                    (Vector128.ConvertToSingle(hi) * vScale).StoreUnsafe(ref dstRef, (nuint)(i + 4));
                }
            }

            for (; i < frames; i++)
            {
                Unsafe.Add(ref dstRef, i) = Unsafe.Add(ref srcRef, i) * Pcm16Scale;
            }

            return;
        }

        if (channels == 2)
        {
            if (Avx2.IsSupported)
            {
                var vOnes256 = Vector256.Create((short)1);
                var vHalfScale256 = Vector256.Create(HalfPcm16Scale);
                for (; i <= frames - 8; i += 8)
                {
                    var vShort = Vector256.LoadUnsafe(ref srcRef, (nuint)(i * 2));
                    var vSumInt = Avx2.MultiplyAddAdjacent(vShort, vOnes256); // 8 x (L + R) in 1 VPMADDWD
                    var vMono = Vector256.ConvertToSingle(vSumInt) * vHalfScale256;
                    vMono.StoreUnsafe(ref dstRef, (nuint)i);
                }
            }

            if (Sse2.IsSupported)
            {
                var vOnes128 = Vector128.Create((short)1);
                var vHalfScale128 = Vector128.Create(HalfPcm16Scale);
                for (; i <= frames - 4; i += 4)
                {
                    var vShort = Vector128.LoadUnsafe(ref srcRef, (nuint)(i * 2));
                    var vSumInt = Sse2.MultiplyAddAdjacent(vShort, vOnes128); // 4 x (L + R) in 1 PMADDWD
                    (Vector128.ConvertToSingle(vSumInt) * vHalfScale128).StoreUnsafe(ref dstRef, (nuint)i);
                }
            }
            else if (AdvSimd.IsSupported)
            {
                var vHalfScale128 = Vector128.Create(HalfPcm16Scale);
                for (; i <= frames - 8; i += 8)
                {
                    var baseSrc = (nuint)(i * 2);
                    var s0 = Vector128.LoadUnsafe(ref srcRef, baseSrc);
                    var s1 = Vector128.LoadUnsafe(ref srcRef, baseSrc + 8);
                    var sum0 = AdvSimd.AddPairwiseWidening(s0); // 4 x (L + R) in 1 NEON SADDLP
                    var sum1 = AdvSimd.AddPairwiseWidening(s1);
                    (Vector128.ConvertToSingle(sum0) * vHalfScale128).StoreUnsafe(ref dstRef, (nuint)i);
                    (Vector128.ConvertToSingle(sum1) * vHalfScale128).StoreUnsafe(ref dstRef, (nuint)(i + 4));
                }

                for (; i <= frames - 4; i += 4)
                {
                    var vShort = Vector128.LoadUnsafe(ref srcRef, (nuint)(i * 2));
                    var sum = AdvSimd.AddPairwiseWidening(vShort);
                    (Vector128.ConvertToSingle(sum) * vHalfScale128).StoreUnsafe(ref dstRef, (nuint)i);
                }
            }
            else if (Vector128.IsHardwareAccelerated)
            {
                var vHalfScale128 = Vector128.Create(HalfPcm16Scale);
                for (; i <= frames - 4; i += 4)
                {
                    var vShort = Vector128.LoadUnsafe(ref srcRef, (nuint)(i * 2));
                    var (lo, hi) = Vector128.Widen(vShort);
                    var monoVec = PairwiseAdd(Vector128.ConvertToSingle(lo), Vector128.ConvertToSingle(hi)) * vHalfScale128;
                    monoVec.StoreUnsafe(ref dstRef, (nuint)i);
                }
            }

            for (; i < frames; i++)
            {
                var baseIdx = i * 2;
                Unsafe.Add(ref dstRef, i) = (Unsafe.Add(ref srcRef, baseIdx) + Unsafe.Add(ref srcRef, baseIdx + 1)) * HalfPcm16Scale;
            }

            return;
        }

        var invChannelsScale = Pcm16Scale / channels;
        for (; i < frames; i++)
        {
            var baseIdx = i * channels;
            var sum = 0.0f;
            for (var ch = 0; ch < channels; ch++)
            {
                sum += Unsafe.Add(ref srcRef, baseIdx + ch);
            }

            Unsafe.Add(ref dstRef, i) = sum * invChannelsScale;
        }
    }

    private static void ConvertFloat32ToMonoSimd(
        ReadOnlySpan<float> floatSamples,
        int channels,
        Span<float> monoDestination)
    {
        var frames = monoDestination.Length;
        ref var srcRef = ref MemoryMarshal.GetReference(floatSamples);
        ref var dstRef = ref MemoryMarshal.GetReference(monoDestination);

        if (channels == 1)
        {
            for (var i = 0; i < frames; i++)
            {
                var s = Unsafe.Add(ref srcRef, i);
                Unsafe.Add(ref dstRef, i) = float.IsNaN(s) ? 0.0f : s;
            }

            return;
        }

        if (channels == 2)
        {
            var i = 0;
            if (Vector128.IsHardwareAccelerated)
            {
                var vHalf = Vector128.Create(0.5f);
                for (; i <= frames - 4; i += 4)
                {
                    var baseSrc = (nuint)(i * 2);
                    var v0 = Vector128.LoadUnsafe(ref srcRef, baseSrc);
                    var v1 = Vector128.LoadUnsafe(ref srcRef, baseSrc + 4);
                    (PairwiseAdd(v0, v1) * vHalf).StoreUnsafe(ref dstRef, (nuint)i);
                }
            }

            for (; i < frames; i++)
            {
                var baseIdx = i * 2;
                Unsafe.Add(ref dstRef, i) = (Unsafe.Add(ref srcRef, baseIdx) + Unsafe.Add(ref srcRef, baseIdx + 1)) * 0.5f;
            }

            if (!float.IsFinite(TensorPrimitives.Sum(monoDestination)))
            {
                for (var f = 0; f < frames; f++)
                {
                    var baseIdx = f * 2;
                    var l = floatSamples[baseIdx];
                    var r = floatSamples[baseIdx + 1];
                    monoDestination[f] = ((float.IsNaN(l) ? 0.0f : l) + (float.IsNaN(r) ? 0.0f : r)) * 0.5f;
                }
            }

            return;
        }

        var invChannels = 1.0f / channels;
        for (var f = 0; f < frames; f++)
        {
            var baseIdx = f * channels;
            var sum = 0.0f;
            for (var ch = 0; ch < channels; ch++)
            {
                var s = Unsafe.Add(ref srcRef, baseIdx + ch);
                sum += float.IsNaN(s) ? 0.0f : s;
            }

            Unsafe.Add(ref dstRef, f) = sum * invChannels;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> PairwiseAdd(Vector128<float> left, Vector128<float> right)
    {
        if (Sse.IsSupported)
        {
            var evens = Sse.Shuffle(left, right, 0b_10_00_10_00);
            var odds = Sse.Shuffle(left, right, 0b_11_01_11_01);
            return evens + odds;
        }

        if (AdvSimd.Arm64.IsSupported)
        {
            return AdvSimd.Arm64.AddPairwise(left, right);
        }

        return Vector128.Create(
            left.GetElement(0) + left.GetElement(1),
            left.GetElement(2) + left.GetElement(3),
            right.GetElement(0) + right.GetElement(1),
            right.GetElement(2) + right.GetElement(3));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float ApplyFir3Tap(float s0, float s1, float s2)
        => (0.25f * (s0 + s2)) + (0.5f * s1);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SanitizeAndClampOutput(Span<float> output)
    {
        if (!float.IsFinite(TensorPrimitives.Sum(output)))
        {
            for (var i = 0; i < output.Length; i++)
            {
                if (float.IsNaN(output[i]))
                {
                    output[i] = 0.0f;
                }
            }
        }

        TensorPrimitives.Clamp(output, -1.0f, 1.0f, output);
    }

    private static void ValidateRatesAndChannels(int sourceSampleRateHz, int sourceChannels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceSampleRateHz);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceChannels);
    }
}
