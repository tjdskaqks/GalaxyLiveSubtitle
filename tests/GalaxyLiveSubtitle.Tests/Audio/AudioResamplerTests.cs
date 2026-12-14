using System.Buffers.Binary;
using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Tests.TestSupport;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Audio;

public sealed class AudioResamplerTests
{
    [Fact]
    public void Downsample48kStereo1kHzSine_ProducesExactOneThirdSamples_AndPreserves1kHzWaveform()
    {
        var resampler = new AudioResampler();
        const int sourceRate = 48_000;
        const int targetRate = 16_000;
        const int channels = 2;
        const double frequencyHz = 1_000.0;
        const int sourceFrames = 4_800; // 100 ms

        var stereo = TestAudioSignals.CreateStereoFloatSine(sourceFrames, sourceRate, frequencyHz);

        var output = resampler.ResampleFloat32To16kMono(stereo, sourceRate, channels);

        Assert.Equal(sourceFrames / 3, output.Length); // 1,600 samples exact

        // 3-tap FIR [0.25, 0.5, 0.25] centered at 3k+1 has exact linear-phase delay of 1/3 output sample
        // and theoretical amplitude gain cos^2(pi * f / sourceRate) ≈ 0.99572 at 1 kHz.
        var expectedGain = MathF.Pow(MathF.Cos((float)(Math.PI * frequencyHz / sourceRate)), 2f);
        double maxAbsError = 0.0;
        for (var k = 0; k < output.Length; k++)
        {
            var expected = expectedGain * MathF.Sin((float)(2.0 * Math.PI * frequencyHz * (k + (1.0 / 3.0)) / targetRate));
            var err = Math.Abs(output[k] - expected);
            if (err > maxAbsError)
            {
                maxAbsError = err;
            }
        }

        Assert.True(maxAbsError < 1e-4, $"Expected max waveform error < 1e-4, actual {maxAbsError:G6}");
    }

    [Fact]
    public void Downsample48kStereoInversePhase_MixesDownToZero()
    {
        var resampler = new AudioResampler();
        const int sourceRate = 48_000;
        const int sourceFrames = 960; // 20 ms
        var stereo = TestAudioSignals.CreateStereoFloatSine(sourceFrames, sourceRate, frequencyHz: 1_000.0, invertRight: true);

        var output = resampler.ResampleFloat32To16kMono(stereo, sourceRate, 2);

        Assert.Equal(320, output.Length);
        Assert.All(output, sample => Assert.InRange(sample, -1e-6f, 1e-6f));
    }

    [Fact]
    public void Downsample48kNyquistTone_IsAttenuatedByAntiAliasingFir()
    {
        var resampler = new AudioResampler();
        const int sourceFrames = 300;
        var mono = new float[sourceFrames];
        for (var i = 0; i < sourceFrames; i++)
        {
            // 24 kHz Nyquist oscillation (+1, -1, +1, -1...)
            mono[i] = (i % 2 == 0) ? 1.0f : -1.0f;
        }

        var output = resampler.ResampleFloat32To16kMono(mono, 48_000, 1);

        Assert.Equal(100, output.Length);
        // [0.25, 0.5, 0.25] applied to (+1, -1, +1) = 0.25 - 0.5 + 0.25 = 0.0
        Assert.All(output, sample => Assert.InRange(sample, -1e-6f, 1e-6f));
    }

    [Fact]
    public void DownsampleExtremeValues_ClampsToUnitRange_AndMapsShortMinExactly()
    {
        var resampler = new AudioResampler();

        // PCM16 short.MinValue (-32768) -> exact -1.0f; short.MaxValue -> <= 1.0f
        short[] pcmShorts =
        [
            short.MinValue, short.MinValue,
            short.MinValue, short.MinValue,
            short.MinValue, short.MinValue,
            short.MaxValue, short.MaxValue,
            short.MaxValue, short.MaxValue,
            short.MaxValue, short.MaxValue
        ];

        var pcmOutput = resampler.ResamplePcm16To16kMono(pcmShorts, 48_000, 2);

        Assert.Equal(2, pcmOutput.Length);
        Assert.Equal(-1.0f, pcmOutput[0], precision: 6);
        Assert.InRange(pcmOutput[1], 0.9999f, 1.0f);

        // Float32 out-of-range values (> 1.0f, < -1.0f, NaN)
        resampler.Reset();
        float[] floatInput =
        [
            2.5f, 3.0f, 4.0f,
            -2.5f, -3.5f, -5.0f,
            float.NaN, 0.0f, 0.0f
        ];

        var floatOutput = resampler.ResampleFloat32To16kMono(floatInput, 48_000, 1);

        Assert.Equal(3, floatOutput.Length);
        Assert.Equal(1.0f, floatOutput[0], precision: 6);
        Assert.Equal(-1.0f, floatOutput[1], precision: 6);
        Assert.False(float.IsNaN(floatOutput[2]));
        Assert.InRange(floatOutput[2], -1.0f, 1.0f);
    }

    [Fact]
    public void DownsamplePcm16BytesLittleEndian_MatchesShortOverload()
    {
        var resamplerBytes = new AudioResampler();
        var resamplerShorts = new AudioResampler();
        const int frames = 960;
        var shorts = new short[frames * 2];
        var bytes = new byte[shorts.Length * sizeof(short)];

        for (var i = 0; i < frames; i++)
        {
            var left = (short)(Math.Sin(2.0 * Math.PI * 440.0 * i / 48_000.0) * 28_000);
            var right = (short)(Math.Sin(2.0 * Math.PI * 440.0 * i / 48_000.0) * 20_000);
            shorts[i * 2] = left;
            shorts[i * 2 + 1] = right;
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan((i * 2) * 2, 2), left);
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan((i * 2 + 1) * 2, 2), right);
        }

        var outFromBytes = resamplerBytes.ResamplePcm16To16kMono(bytes, 48_000, 2);
        var outFromShorts = resamplerShorts.ResamplePcm16To16kMono(shorts, 48_000, 2);

        Assert.Equal(outFromShorts.Length, outFromBytes.Length);
        for (var i = 0; i < outFromShorts.Length; i++)
        {
            Assert.Equal(outFromShorts[i], outFromBytes[i], precision: 6);
        }
    }

    [Fact]
    public void Downsample44_1kHzTo16kHz_UsesLinearInterpolation_WithAccurateCountAndWaveform()
    {
        var resampler = new AudioResampler();
        const int sourceRate = 44_100;
        const int targetRate = 16_000;
        const double frequencyHz = 500.0;
        const int sourceFrames = 4_410; // 100 ms

        var stereo = TestAudioSignals.CreateStereoFloatSine(sourceFrames, sourceRate, frequencyHz);

        var output = resampler.ResampleFloat32To16kMono(stereo, sourceRate, 2);

        Assert.Equal(1_600, output.Length);

        double maxAbsError = 0.0;
        for (var k = 0; k < output.Length; k++)
        {
            var expected = MathF.Sin((float)(2.0 * Math.PI * frequencyHz * k / targetRate));
            var err = Math.Abs(output[k] - expected);
            if (err > maxAbsError)
            {
                maxAbsError = err;
            }
        }

        Assert.True(maxAbsError < 0.01, $"Expected linear interpolation error < 0.01 at 500 Hz, actual {maxAbsError:G6}");
    }

    [Fact]
    public void DownsampleMultiChunkStreaming_MatchesSingleShot_AndResetClearsState()
    {
        const int sourceRate = 48_000;
        const int totalFrames = 900; // 300 output frames
        var fullInput = TestAudioSignals.CreateStereoFloatSine(totalFrames, sourceRate, frequencyHz: 750.0);

        // Single-shot baseline
        var baselineResampler = new AudioResampler();
        var baseline = baselineResampler.ResampleFloat32To16kMono(fullInput, sourceRate, 2);

        // Chunked streaming with non-multiple-of-3 chunk sizes (100, 127, 250, 423 -> sum 900)
        var streamingResampler = new AudioResampler();
        int[] chunkSizes = [100, 127, 250, 423];
        var streamed = new List<float>(baseline.Length);
        var offsetFrames = 0;
        foreach (var frames in chunkSizes)
        {
            var slice = fullInput.AsSpan(offsetFrames * 2, frames * 2);
            streamed.AddRange(streamingResampler.ResampleFloat32To16kMono(slice, sourceRate, 2));
            offsetFrames += frames;
        }

        Assert.Equal(baseline.Length, streamed.Count);
        for (var i = 0; i < baseline.Length; i++)
        {
            Assert.Equal(baseline[i], streamed[i], precision: 6);
        }

        // Leave 1 leftover frame in state, then Reset(), then feed a fresh signal
        var partial = new float[2] { 0.9f, 0.9f };
        var partialOut = streamingResampler.ResampleFloat32To16kMono(partial, sourceRate, 2);
        Assert.Empty(partialOut);

        streamingResampler.Reset();

        // After Reset(), feeding 3 silent frames should produce exact 0.0f (no 0.9f bleed from before Reset)
        var silenceAfterReset = new float[6];
        var afterResetOut = streamingResampler.ResampleFloat32To16kMono(silenceAfterReset, sourceRate, 2);
        Assert.Single(afterResetOut);
        Assert.Equal(0.0f, afterResetOut[0], precision: 6);
    }

    [Fact]
    public void Downsample44_1kHzMultiChunkStreaming_MatchesSingleShot()
    {
        const int sourceRate = 44_100;
        const int totalFrames = 4_410;
        var fullInput = TestAudioSignals.CreateMonoFloatSine(totalFrames, sourceRate, frequencyHz: 600.0);

        var baseline = new AudioResampler().ResampleFloat32To16kMono(fullInput, sourceRate, 1);

        var streaming = new AudioResampler();
        var streamed = new List<float>(baseline.Length);
        int[] chunks = [500, 731, 1_000, 1_179, 1_000];
        var offset = 0;
        foreach (var len in chunks)
        {
            streamed.AddRange(streaming.ResampleFloat32To16kMono(fullInput.AsSpan(offset, len), sourceRate, 1));
            offset += len;
        }

        Assert.Equal(baseline.Length, streamed.Count);
        for (var i = 0; i < baseline.Length; i++)
        {
            Assert.Equal(baseline[i], streamed[i], precision: 5);
        }
    }

    [Fact]
    public void Downsample16kHzPassThrough_AndMultiChannelMixdown_WorkCorrectly()
    {
        var resampler = new AudioResampler();

        // 16kHz mono pass-through
        float[] mono16k = [0.25f, -0.5f, 0.75f];
        var passOut = resampler.ResampleFloat32To16kMono(mono16k, 16_000, 1);
        Assert.Equal(mono16k, passOut);

        // 16kHz 4-channel average mixdown: (0.2 + 0.4 + 0.6 + 0.8) / 4 = 0.5
        resampler.Reset();
        float[] quad16k = [0.2f, 0.4f, 0.6f, 0.8f, -0.4f, -0.4f, -0.4f, -0.4f];
        var quadOut = resampler.ResampleFloat32To16kMono(quad16k, 16_000, 4);
        Assert.Equal(2, quadOut.Length);
        Assert.Equal(0.5f, quadOut[0], precision: 5);
        Assert.Equal(-0.4f, quadOut[1], precision: 5);
    }

    [Fact]
    public void Downsample_WithInvalidArgumentsOrSmallDestination_ThrowsArgumentException()
    {
        var resampler = new AudioResampler();
        var input = new float[12];
        var smallDest = new float[1];

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            resampler.DownsampleFloat32To16kMono(input, 0, 2, new float[10]));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            resampler.DownsampleFloat32To16kMono(input, 48_000, 0, new float[10]));
        Assert.Throws<ArgumentException>(() =>
            resampler.DownsampleFloat32To16kMono(input, 48_000, 2, smallDest)); // needs 2 outputs
        Assert.Throws<ArgumentException>(() =>
            resampler.DownsamplePcm16To16kMono(new byte[3], 48_000, 2, new float[10])); // misaligned bytes
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(1, 21)]
    [InlineData(1, 960)]
    [InlineData(2, 3)]
    [InlineData(2, 21)]
    [InlineData(2, 960)]
    [InlineData(4, 15)]
    public void DownsamplePcm16Simd_MatchesExactScalarReferenceAcrossVectorAndTailLengths(int channels, int sourceFrames)
    {
        var shorts = new short[sourceFrames * channels];
        for (var i = 0; i < shorts.Length; i++)
        {
            shorts[i] = (short)(Math.Sin(0.13 * i) * 30_000);
        }

        // Scalar reference: convert to mono float then apply 3-tap FIR [0.25, 0.5, 0.25]
        var monoRef = new float[sourceFrames];
        for (var f = 0; f < sourceFrames; f++)
        {
            var sum = 0.0f;
            for (var c = 0; c < channels; c++)
            {
                sum += shorts[(f * channels) + c] / 32_768.0f;
            }

            monoRef[f] = sum / channels;
        }

        var expected = new float[sourceFrames / 3];
        for (var k = 0; k < expected.Length; k++)
        {
            expected[k] = Math.Clamp((0.25f * monoRef[k * 3]) + (0.5f * monoRef[(k * 3) + 1]) + (0.25f * monoRef[(k * 3) + 2]), -1.0f, 1.0f);
        }

        var resampler = new AudioResampler();
        var actual = resampler.ResamplePcm16To16kMono(shorts, 48_000, channels);

        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], actual[i], precision: 5);
        }
    }
}
