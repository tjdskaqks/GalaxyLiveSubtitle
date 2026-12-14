using System.Numerics.Tensors;

namespace GalaxyLiveSubtitle.Core.Audio;

/// <summary>
/// Zero-allocation adaptive automatic gain control (AGC) tuned for speaker-to-microphone capture
/// (e.g. Samsung Internet Secret Mode videos played indoors at 30-40% speaker volume).
/// Includes a noise-floor gate so silent room hiss is never amplified into false Silero VAD triggers,
/// and a smooth soft-knee peak limiter capped at +/-0.95 to prevent distortion on sudden shouts.
/// </summary>
public sealed class MicrophoneAutoGain
{
    public const float DefaultTargetRms = 0.125f;      // ~-18 dBFS
    public const float DefaultNoiseFloorRms = 0.0025f; // ~-52 dBFS
    public const float DefaultMaxGain = 4.0f;          // +12 dB
    public const float DefaultSoftClipThreshold = 0.85f;
    public const float DefaultCeiling = 0.95f;

    private const float ReleaseToUnityAlpha = 0.08f;
    private const float BoostAttackAlpha = 0.22f;
    private const float DuckAttackAlpha = 0.45f;

    private readonly float _targetRms;
    private readonly float _noiseFloorRms;
    private readonly float _maxGain;
    private readonly float _softClipThreshold;
    private readonly float _ceiling;

    private float _currentGain = 1.0f;

    public MicrophoneAutoGain(
        float targetRms = DefaultTargetRms,
        float noiseFloorRms = DefaultNoiseFloorRms,
        float maxGain = DefaultMaxGain,
        float softClipThreshold = DefaultSoftClipThreshold,
        float ceiling = DefaultCeiling)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetRms);
        ArgumentOutOfRangeException.ThrowIfNegative(noiseFloorRms);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxGain, 1.0f);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(softClipThreshold);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ceiling, softClipThreshold);

        _targetRms = targetRms;
        _noiseFloorRms = noiseFloorRms;
        _maxGain = maxGain;
        _softClipThreshold = softClipThreshold;
        _ceiling = ceiling;
    }

    public float CurrentGain => Volatile.Read(ref _currentGain);

    public void Reset() => Volatile.Write(ref _currentGain, 1.0f);

    public void ProcessInPlace(Span<float> samples16kMono)
    {
        if (samples16kMono.IsEmpty)
        {
            return;
        }

        var sumSq = TensorPrimitives.SumOfSquares(samples16kMono);
        if (!float.IsFinite(sumSq) || sumSq <= 0f)
        {
            var decayed = _currentGain + ((1.0f - _currentGain) * ReleaseToUnityAlpha);
            Volatile.Write(ref _currentGain, decayed);
            return;
        }

        var rms = MathF.Sqrt(sumSq / samples16kMono.Length);
        var gain = _currentGain;

        if (rms < _noiseFloorRms)
        {
            gain += (1.0f - gain) * ReleaseToUnityAlpha;
        }
        else
        {
            var desiredGain = Math.Clamp(_targetRms / rms, 1.0f, _maxGain);
            var alpha = desiredGain < gain ? DuckAttackAlpha : BoostAttackAlpha;
            gain += (desiredGain - gain) * alpha;
        }

        gain = Math.Clamp(gain, 1.0f, _maxGain);
        Volatile.Write(ref _currentGain, gain);

        if (gain > 1.001f)
        {
            TensorPrimitives.Multiply(samples16kMono, gain, samples16kMono);
        }

        var kneeHeadroom = _ceiling - _softClipThreshold;
        for (var i = 0; i < samples16kMono.Length; i++)
        {
            var s = samples16kMono[i];
            if (!float.IsFinite(s))
            {
                samples16kMono[i] = 0f;
                continue;
            }

            var abs = MathF.Abs(s);
            if (abs > _softClipThreshold)
            {
                var excess = abs - _softClipThreshold;
                var compressed = _softClipThreshold + (kneeHeadroom * MathF.Tanh(excess / kneeHeadroom));
                var limited = MathF.Min(compressed, _ceiling);
                samples16kMono[i] = MathF.CopySign(limited, s);
            }
        }
    }
}
