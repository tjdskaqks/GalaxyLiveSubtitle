namespace GalaxyLiveSubtitle.Core.Audio;

public sealed record SeekDetectorOptions(
    long TimestampGapThresholdMs = 650,
    float SilenceRmsThreshold = 0.002f,
    float BurstRmsThreshold = 0.05f,
    int MinStallFramesBeforeBurst = 10,
    long MinStallDurationMs = 550,
    bool EnableEnergyBurstDetection = true)
{
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(TimestampGapThresholdMs);
        ArgumentOutOfRangeException.ThrowIfNegative(SilenceRmsThreshold);
        if (BurstRmsThreshold <= SilenceRmsThreshold)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BurstRmsThreshold),
                BurstRmsThreshold,
                $"BurstRmsThreshold must be greater than SilenceRmsThreshold ({SilenceRmsThreshold}).");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(MinStallFramesBeforeBurst, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(MinStallDurationMs);
    }
}

/// <summary>
/// Detects playback timeline seeks and abrupt stream discontinuities using timestamp jumps/rewinds
/// and an optional post-stall energy burst heuristic that avoids false positives on normal 0.35s-0.5s speech pauses.
/// </summary>
public sealed class SeekDiscontinuityDetector
{
    private bool _hasLastTimestamp;
    private long _lastTimestampMs;
    private bool _hasSeenActiveAudio;
    private int _consecutiveSilenceFrames;
    private long _silenceStartTimestampMs;

    public SeekDiscontinuityDetector(SeekDetectorOptions? options = null)
    {
        Options = options ?? new SeekDetectorOptions();
        Options.Validate();
    }

    public SeekDetectorOptions Options { get; }

    public void Reset()
    {
        _hasLastTimestamp = false;
        _lastTimestampMs = 0;
        _hasSeenActiveAudio = false;
        _consecutiveSilenceFrames = 0;
        _silenceStartTimestampMs = 0;
    }

    /// <summary>
    /// Non-mutating check indicating whether <paramref name="timestampMs"/> represents a timeline jump or rewind
    /// relative to the previous frame.
    /// </summary>
    public bool IsTimestampDiscontinuity(long timestampMs)
    {
        if (!_hasLastTimestamp)
        {
            return false;
        }

        var deltaMs = timestampMs - _lastTimestampMs;
        return deltaMs < 0 || deltaMs >= Options.TimestampGapThresholdMs;
    }

    public bool EvaluateFrame(ReadOnlySpan<float> samples16kMono, long timestampMs)
    {
        var rms = ComputeRms(samples16kMono);

        if (!_hasLastTimestamp)
        {
            _hasLastTimestamp = true;
            _lastTimestampMs = timestampMs;
            if (rms > Options.SilenceRmsThreshold)
            {
                _hasSeenActiveAudio = true;
            }

            return false;
        }

        var deltaMs = timestampMs - _lastTimestampMs;
        if (deltaMs < 0 || deltaMs >= Options.TimestampGapThresholdMs)
        {
            _lastTimestampMs = timestampMs;
            _consecutiveSilenceFrames = 0;
            _silenceStartTimestampMs = 0;
            if (rms > Options.SilenceRmsThreshold)
            {
                _hasSeenActiveAudio = true;
            }

            return true;
        }

        var isBurstDiscontinuity = false;

        if (rms <= Options.SilenceRmsThreshold)
        {
            if (_consecutiveSilenceFrames == 0)
            {
                _silenceStartTimestampMs = timestampMs;
            }

            _consecutiveSilenceFrames++;
        }
        else
        {
            if (Options.EnableEnergyBurstDetection &&
                _hasSeenActiveAudio &&
                _consecutiveSilenceFrames >= Options.MinStallFramesBeforeBurst &&
                rms >= Options.BurstRmsThreshold)
            {
                var stallDurationMs = timestampMs - _silenceStartTimestampMs;
                if (stallDurationMs >= Options.MinStallDurationMs)
                {
                    isBurstDiscontinuity = true;
                }
            }

            _hasSeenActiveAudio = true;
            _consecutiveSilenceFrames = 0;
            _silenceStartTimestampMs = 0;
        }

        _lastTimestampMs = timestampMs;
        return isBurstDiscontinuity;
    }

    public static float ComputeRms(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty)
        {
            return 0.0f;
        }

        var sumSquares = 0.0;
        foreach (var s in samples)
        {
            sumSquares += s * (double)s;
        }

        return (float)Math.Sqrt(sumSquares / samples.Length);
    }
}
