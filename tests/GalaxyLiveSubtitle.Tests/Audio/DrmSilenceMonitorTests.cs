using GalaxyLiveSubtitle.Core.Audio;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Audio;

public sealed class DrmSilenceMonitorTests
{
    private const int SampleRate = 16_000;

    [Fact]
    public void InternalMedia_ContinuousDigitalSilence8Seconds_TriggersDrmSuspectedOnce()
    {
        var monitor = new DrmSilenceMonitor();
        var transitions = new List<bool>();
        monitor.DrmSuspectedChanged += (_, suspected) => transitions.Add(suspected);

        var silent1s = new float[SampleRate]; // all 0.0f -> rms == 0 <= 1e-6f

        for (var sec = 1; sec <= 7; sec++)
        {
            Assert.False(monitor.ObserveFrame(silent1s, AudioSourceMode.InternalMedia, SampleRate));
        }

        Assert.False(monitor.IsDrmSuspected);
        Assert.Empty(transitions);

        // 8th second crosses 8,000ms threshold
        Assert.True(monitor.ObserveFrame(silent1s, AudioSourceMode.InternalMedia, SampleRate));
        Assert.True(monitor.IsDrmSuspected);
        Assert.Equal([true], transitions);

        // Additional silent frames must NOT emit duplicate notifications
        Assert.True(monitor.ObserveFrame(silent1s, AudioSourceMode.InternalMedia, SampleRate));
        Assert.True(monitor.ObserveFrame(silent1s, AudioSourceMode.InternalMedia, SampleRate));
        Assert.Equal([true], transitions);
    }

    [Fact]
    public void InternalMedia_NormalAudioFrame_ResetsSilenceAndClearsDrmWarning()
    {
        var monitor = new DrmSilenceMonitor();
        var transitions = new List<bool>();
        monitor.DrmSuspectedChanged += (_, suspected) => transitions.Add(suspected);

        var silent4s = new float[SampleRate * 4];
        monitor.ObserveFrame(silent4s, AudioSourceMode.InternalMedia, SampleRate);
        monitor.ObserveFrame(silent4s, AudioSourceMode.InternalMedia, SampleRate);
        Assert.True(monitor.IsDrmSuspected);

        var speechFrame = new float[SampleRate / 10];
        Array.Fill(speechFrame, 0.05f);

        Assert.False(monitor.ObserveFrame(speechFrame, AudioSourceMode.InternalMedia, SampleRate));
        Assert.False(monitor.IsDrmSuspected);
        Assert.Equal(0d, monitor.ConsecutiveSilenceMs);
        Assert.Equal([true, false], transitions);
    }

    [Fact]
    public void InternalMedia_SubThresholdNoise_StillCountsAsDigitalSilence()
    {
        var monitor = new DrmSilenceMonitor();
        var nearZero = new float[SampleRate * 8];
        Array.Fill(nearZero, 5e-7f); // rms == 5e-7f <= 1e-6f

        Assert.True(monitor.ObserveFrame(nearZero, AudioSourceMode.InternalMedia, SampleRate));
        Assert.True(monitor.IsDrmSuspected);
    }

    [Fact]
    public void MicrophoneMode_NeverTriggersDrmWarning_AndClearsExistingWarning()
    {
        var monitor = new DrmSilenceMonitor();
        var transitions = new List<bool>();
        monitor.DrmSuspectedChanged += (_, suspected) => transitions.Add(suspected);

        var silent8s = new float[SampleRate * 8];
        Assert.False(monitor.ObserveFrame(silent8s, AudioSourceMode.Microphone, SampleRate));
        Assert.False(monitor.IsDrmSuspected);
        Assert.Empty(transitions);

        // Trigger in InternalMedia then switch to Microphone
        Assert.True(monitor.ObserveFrame(silent8s, AudioSourceMode.InternalMedia, SampleRate));
        Assert.False(monitor.ObserveFrame(silent8s, AudioSourceMode.Microphone, SampleRate));
        Assert.False(monitor.IsDrmSuspected);
        Assert.Equal([true, false], transitions);
    }

    [Fact]
    public void Reset_ClearsActiveWarningAndCounter()
    {
        var monitor = new DrmSilenceMonitor();
        var silent8s = new float[SampleRate * 8];
        monitor.ObserveFrame(silent8s, AudioSourceMode.InternalMedia, SampleRate);
        Assert.True(monitor.IsDrmSuspected);

        monitor.Reset();

        Assert.False(monitor.IsDrmSuspected);
        Assert.Equal(0d, monitor.ConsecutiveSilenceMs);
    }
}
