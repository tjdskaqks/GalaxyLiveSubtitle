using System.Numerics.Tensors;

namespace GalaxyLiveSubtitle.Core.Audio;

public enum AudioSourceMode
{
    InternalMedia = 0,
    Microphone = 1
}

/// <summary>
/// Detects sustained pure digital silence (RMS &lt;= 1e-6) during <see cref="AudioSourceMode.InternalMedia"/>
/// playback capture, which strongly indicates DRM-protected OTT streams blocking AudioPlaybackCapture.
/// </summary>
public sealed class DrmSilenceMonitor
{
    public const int DefaultSilenceThresholdMs = 8_000;
    public const int DefaultActivePlaybackBlockedThresholdMs = 2_800;
    public const float DefaultSilenceRmsThreshold = 1e-6f;
    public const int DefaultSampleRateHz = 16_000;

    private readonly Lock _lock = new();
    private readonly double _silenceThresholdMs;
    private readonly double _activePlaybackBlockedThresholdMs;
    private readonly float _silenceRmsThreshold;
    private readonly int _defaultSampleRateHz;
    private readonly Func<bool>? _isSystemMediaPlayingProvider;

    private double _consecutiveSilenceMs;
    private bool _isDrmSuspected;

    public DrmSilenceMonitor(
        int silenceThresholdMs = DefaultSilenceThresholdMs,
        float silenceRmsThreshold = DefaultSilenceRmsThreshold,
        int sampleRateHz = DefaultSampleRateHz,
        int activePlaybackBlockedThresholdMs = DefaultActivePlaybackBlockedThresholdMs,
        Func<bool>? isSystemMediaPlayingProvider = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(silenceThresholdMs);
        ArgumentOutOfRangeException.ThrowIfNegative(silenceRmsThreshold);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRateHz);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(activePlaybackBlockedThresholdMs);

        _silenceThresholdMs = silenceThresholdMs;
        _activePlaybackBlockedThresholdMs = activePlaybackBlockedThresholdMs;
        _silenceRmsThreshold = silenceRmsThreshold;
        _defaultSampleRateHz = sampleRateHz;
        _isSystemMediaPlayingProvider = isSystemMediaPlayingProvider;
    }

    public bool IsDrmSuspected
    {
        get
        {
            lock (_lock)
            {
                return _isDrmSuspected;
            }
        }
    }

    public double ConsecutiveSilenceMs
    {
        get
        {
            lock (_lock)
            {
                return _consecutiveSilenceMs;
            }
        }
    }

    public event EventHandler<bool>? DrmSuspectedChanged;

    public bool ObserveFrame(
        ReadOnlySpan<float> samples,
        AudioSourceMode sourceMode,
        int? sampleRateHz = null)
    {
        bool? stateTransition = null;
        bool currentState;

        if (sourceMode != AudioSourceMode.InternalMedia)
        {
            lock (_lock)
            {
                _consecutiveSilenceMs = 0d;
                if (_isDrmSuspected)
                {
                    _isDrmSuspected = false;
                    stateTransition = false;
                }

                currentState = _isDrmSuspected;
            }

            if (stateTransition.HasValue)
            {
                DrmSuspectedChanged?.Invoke(this, stateTransition.Value);
            }

            return currentState;
        }

        if (samples.IsEmpty)
        {
            return IsDrmSuspected;
        }

        // When OS active-playback state is wired (AudioManager.IsMusicActive), ignore silence while paused
        // so paused videos never false-trigger fallback; when actively playing yet receiving zeros, trigger in 2.8s.
        var hasSystemPlaybackProbe = _isSystemMediaPlayingProvider is not null;
        if (hasSystemPlaybackProbe && !_isSystemMediaPlayingProvider!())
        {
            lock (_lock)
            {
                _consecutiveSilenceMs = 0d;
                currentState = _isDrmSuspected;
            }

            return currentState;
        }

        var effectiveThresholdMs = hasSystemPlaybackProbe
            ? _activePlaybackBlockedThresholdMs
            : _silenceThresholdMs;

        var rate = sampleRateHz ?? _defaultSampleRateHz;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rate);

        var sumOfSquares = TensorPrimitives.SumOfSquares(samples);
        var rms = MathF.Sqrt(sumOfSquares / samples.Length);
        var frameMs = samples.Length * 1_000.0 / rate;

        lock (_lock)
        {
            if (rms <= _silenceRmsThreshold)
            {
                _consecutiveSilenceMs += frameMs;
                if (!_isDrmSuspected && _consecutiveSilenceMs >= effectiveThresholdMs)
                {
                    _isDrmSuspected = true;
                    stateTransition = true;
                }
            }
            else
            {
                _consecutiveSilenceMs = 0d;
                if (_isDrmSuspected)
                {
                    _isDrmSuspected = false;
                    stateTransition = false;
                }
            }

            currentState = _isDrmSuspected;
        }

        if (stateTransition.HasValue)
        {
            DrmSuspectedChanged?.Invoke(this, stateTransition.Value);
        }

        return currentState;
    }

    public void Reset()
    {
        var notifyClear = false;
        lock (_lock)
        {
            _consecutiveSilenceMs = 0d;
            if (_isDrmSuspected)
            {
                _isDrmSuspected = false;
                notifyClear = true;
            }
        }

        if (notifyClear)
        {
            DrmSuspectedChanged?.Invoke(this, false);
        }
    }
}
