using GalaxyLiveSubtitle.Core.Audio;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Audio;

public sealed class MicrophoneAutoGainTests
{
    [Fact]
    public void ProcessInPlace_SilenceBelowNoiseFloor_DoesNotAmplifyRoomHiss()
    {
        var agc = new MicrophoneAutoGain();
        var hiss = CreateSineWave(sampleCount: 320, amplitude: 0.001f); // RMS ~0.0007 < 0.0025 noise floor
        var originalRms = ComputeRms(hiss);

        for (var i = 0; i < 10; i++)
        {
            var frame = (float[])hiss.Clone();
            agc.ProcessInPlace(frame);
            Assert.InRange(agc.CurrentGain, 0.99f, 1.05f);
            Assert.True(ComputeRms(frame) <= originalRms * 1.1f);
        }
    }

    [Fact]
    public void ProcessInPlace_QuietSpeakerSpeech_ConvergesUpwardWithinMaxGain()
    {
        var agc = new MicrophoneAutoGain();
        var quietAmplitude = 0.035f; // RMS ~0.0247 (typical 30-40% Galaxy speaker indoors)
        float lastRms = 0f;

        for (var i = 0; i < 20; i++)
        {
            var frame = CreateSineWave(sampleCount: 320, amplitude: quietAmplitude);
            agc.ProcessInPlace(frame);
            lastRms = ComputeRms(frame);
        }

        Assert.InRange(agc.CurrentGain, 2.5f, MicrophoneAutoGain.DefaultMaxGain + 0.01f);
        Assert.True(lastRms >= 0.08f, $"Expected boosted RMS >= 0.08, got {lastRms:F4}");
        Assert.True(lastRms <= 0.16f, $"Expected boosted RMS <= 0.16, got {lastRms:F4}");
    }

    [Fact]
    public void ProcessInPlace_LoudShoutTransient_SoftLimitsWithinCeilingAndDucksGain()
    {
        var agc = new MicrophoneAutoGain();

        // Warm up gain on quiet speech first
        for (var i = 0; i < 15; i++)
        {
            agc.ProcessInPlace(CreateSineWave(sampleCount: 320, amplitude: 0.03f));
        }

        var boostedGain = agc.CurrentGain;
        Assert.True(boostedGain > 2.5f);

        // Sudden loud shout / explosion at 0.90 amplitude
        var loudFrame = CreateSineWave(sampleCount: 320, amplitude: 0.90f);
        agc.ProcessInPlace(loudFrame);

        Assert.True(agc.CurrentGain < boostedGain, "Gain should duck quickly on loud transient.");
        foreach (var sample in loudFrame)
        {
            Assert.True(float.IsFinite(sample));
            Assert.InRange(sample, -MicrophoneAutoGain.DefaultCeiling, MicrophoneAutoGain.DefaultCeiling);
        }
    }

    [Fact]
    public void Reset_RestoresGainToUnity()
    {
        var agc = new MicrophoneAutoGain();
        for (var i = 0; i < 10; i++)
        {
            agc.ProcessInPlace(CreateSineWave(sampleCount: 320, amplitude: 0.03f));
        }

        Assert.True(agc.CurrentGain > 1.5f);
        agc.Reset();
        Assert.Equal(1.0f, agc.CurrentGain, precision: 4);
    }

    [Fact]
    public async Task AudioCaptureChannelProducer_WithAutoGainEnabled_BoostsQuietMicFrames_WhileDefaultLeavesUntouched()
    {
        var format = new AudioCaptureFormat(SampleRateHz: 16_000, Channels: 1, TargetSampleRateHz: 16_000);
        using var boostedProducer = new AudioCaptureChannelProducer(format, microphoneAutoGain: new MicrophoneAutoGain());
        using var plainProducer = new AudioCaptureChannelProducer(format);

        // Quiet 16kHz mono PCM16 speech (~0.03 amplitude -> ~983 int16)
        var pcm16 = new short[320];
        for (var i = 0; i < pcm16.Length; i++)
        {
            pcm16[i] = (short)Math.Round(Math.Sin(2.0 * Math.PI * 440.0 * i / 16_000.0) * 983.0);
        }

        float boostedRms = 0f;
        float plainRms = 0f;

        for (var f = 0; f < 12; f++)
        {
            var ts = f * 20L;
            Assert.True(boostedProducer.PublishPcm16Frame(pcm16, ts));
            Assert.True(plainProducer.PublishPcm16Frame(pcm16, ts));

            using var boostedPacket = await boostedProducer.Reader.ReadAsync();
            using var plainPacket = await plainProducer.Reader.ReadAsync();
            boostedRms = ComputeRms(boostedPacket.Span);
            plainRms = ComputeRms(plainPacket.Span);
        }

        Assert.True(boostedRms > plainRms * 2.0f, $"Expected boosted RMS ({boostedRms:F4}) > 2x plain RMS ({plainRms:F4}).");
        Assert.InRange(plainRms, 0.015f, 0.030f);
    }

    private static float[] CreateSineWave(int sampleCount, float amplitude)
    {
        var buffer = new float[sampleCount];
        for (var i = 0; i < sampleCount; i++)
        {
            buffer[i] = MathF.Sin(2f * MathF.PI * 440f * i / 16_000f) * amplitude;
        }

        return buffer;
    }

    private static float ComputeRms(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty)
        {
            return 0f;
        }

        double sumSq = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            sumSq += samples[i] * (double)samples[i];
        }

        return (float)Math.Sqrt(sumSq / samples.Length);
    }
}
