using GalaxyLiveSubtitle.Core.Audio;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Audio;

public sealed class SeekDiscontinuityDetectorTests
{
    private static float[] CreateConstantAmplitudeFrame(float amplitude, int length = 320)
    {
        var samples = new float[length];
        for (var i = 0; i < length; i++)
        {
            samples[i] = (i % 2 == 0) ? amplitude : -amplitude;
        }

        return samples;
    }

    [Fact]
    public void ContinuousSpeechFrames_ReturnFalse()
    {
        var detector = new SeekDiscontinuityDetector();
        var speech = CreateConstantAmplitudeFrame(0.12f);

        for (var i = 0; i < 50; i++)
        {
            Assert.False(detector.EvaluateFrame(speech, i * 20L));
        }
    }

    [Fact]
    public void TimestampGapAtOrAboveThreshold_DetectsDiscontinuity()
    {
        var detector = new SeekDiscontinuityDetector(new SeekDetectorOptions(TimestampGapThresholdMs: 650));
        var speech = CreateConstantAmplitudeFrame(0.10f);

        Assert.False(detector.EvaluateFrame(speech, 1_000));
        Assert.False(detector.EvaluateFrame(speech, 1_020));
        Assert.False(detector.EvaluateFrame(speech, 1_669)); // 649ms delta -> below threshold
        Assert.True(detector.EvaluateFrame(speech, 2_319));  // 650ms delta -> discontinuity!
        Assert.False(detector.EvaluateFrame(speech, 2_339)); // resumes cleanly
    }

    [Fact]
    public void TimestampRewind_DetectsDiscontinuity()
    {
        var detector = new SeekDiscontinuityDetector();
        var speech = CreateConstantAmplitudeFrame(0.10f);

        Assert.False(detector.EvaluateFrame(speech, 5_000));
        Assert.False(detector.EvaluateFrame(speech, 5_020));
        Assert.True(detector.EvaluateFrame(speech, 2_500));  // rewound 2.5s
        Assert.False(detector.EvaluateFrame(speech, 2_520)); // continues cleanly from new position
    }

    [Theory]
    [InlineData(350)]
    [InlineData(500)]
    public void NormalConversationalSilencePause_DoesNotFalseTrigger(int pauseDurationMs)
    {
        var detector = new SeekDiscontinuityDetector();
        var speech = CreateConstantAmplitudeFrame(0.12f);
        var silence = CreateConstantAmplitudeFrame(0.0005f);

        long ts = 0;
        // Initial active speech (200 ms)
        for (var i = 0; i < 10; i++)
        {
            Assert.False(detector.EvaluateFrame(speech, ts));
            ts += 20;
        }

        // Conversational pause (0.35s or 0.50s)
        var pauseFrames = pauseDurationMs / 20;
        for (var i = 0; i < pauseFrames; i++)
        {
            Assert.False(detector.EvaluateFrame(silence, ts));
            ts += 20;
        }

        // Next spoken sentence starts immediately after normal pause
        Assert.False(detector.EvaluateFrame(speech, ts));
    }

    [Fact]
    public void ExtendedDigitalSilenceStallFollowedByAbruptBurst_DetectsDiscontinuity()
    {
        var detector = new SeekDiscontinuityDetector(new SeekDetectorOptions(
            TimestampGapThresholdMs: 650,
            SilenceRmsThreshold: 0.002f,
            BurstRmsThreshold: 0.05f,
            MinStallFramesBeforeBurst: 10,
            MinStallDurationMs: 550,
            EnableEnergyBurstDetection: true));

        var speech = CreateConstantAmplitudeFrame(0.10f);
        var digitalSilence = new float[320];
        var abruptBurst = CreateConstantAmplitudeFrame(0.20f);

        long ts = 0;
        // Prior active playback
        for (var i = 0; i < 5; i++)
        {
            Assert.False(detector.EvaluateFrame(speech, ts));
            ts += 20;
        }

        // 700ms stall (35 silent frames at 20ms each, timestamps keep ticking while audio stream is stalled)
        for (var i = 0; i < 35; i++)
        {
            Assert.False(detector.EvaluateFrame(digitalSilence, ts));
            ts += 20;
        }

        // Sudden loud burst from new scene after seek/buffer stall
        Assert.True(detector.EvaluateFrame(abruptBurst, ts));
        // Subsequent frame in new scene is normal
        Assert.False(detector.EvaluateFrame(abruptBurst, ts + 20));
    }

    [Fact]
    public void InitialStartupSilenceBeforeFirstSpeech_DoesNotFalseTrigger()
    {
        var detector = new SeekDiscontinuityDetector();
        var silence = new float[320];
        var speech = CreateConstantAmplitudeFrame(0.18f);

        long ts = 0;
        for (var i = 0; i < 50; i++) // 1 full second of initial silence
        {
            Assert.False(detector.EvaluateFrame(silence, ts));
            ts += 20;
        }

        // First spoken word should NOT be flagged as a seek
        Assert.False(detector.EvaluateFrame(speech, ts));
    }

    [Fact]
    public void Reset_ClearsPreviousTimestampAndStallState()
    {
        var detector = new SeekDiscontinuityDetector();
        var speech = CreateConstantAmplitudeFrame(0.12f);

        Assert.False(detector.EvaluateFrame(speech, 10_000));
        detector.Reset();

        // After Reset, timestamp 100ms is treated as a fresh baseline, not a rewind
        Assert.False(detector.EvaluateFrame(speech, 100));
    }
}
