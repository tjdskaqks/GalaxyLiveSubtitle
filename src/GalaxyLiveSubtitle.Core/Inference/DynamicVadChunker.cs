using GalaxyLiveSubtitle.Core.Abstractions;

namespace GalaxyLiveSubtitle.Core.Inference;

public sealed record VadChunkingOptions(
    int SampleRateHz = 16_000,
    int SilenceFlushMs = 350,
    int MaxUtteranceMs = 4_500,
    int MinUtteranceMs = 180)
{
    public int SilenceFlushSamples => (int)((long)SampleRateHz * SilenceFlushMs / 1_000L);
    public int MaxUtteranceSamples => (int)((long)SampleRateHz * MaxUtteranceMs / 1_000L);
    public int MinUtteranceSamples => (int)((long)SampleRateHz * MinUtteranceMs / 1_000L);

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(SampleRateHz);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(SilenceFlushMs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxUtteranceMs);
        ArgumentOutOfRangeException.ThrowIfNegative(MinUtteranceMs);

        if (MinUtteranceMs > MaxUtteranceMs)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MinUtteranceMs),
                MinUtteranceMs,
                $"MinUtteranceMs ({MinUtteranceMs}) cannot exceed MaxUtteranceMs ({MaxUtteranceMs}).");
        }
    }
}

public sealed class DynamicVadChunker
{
    private readonly VadChunkingOptions _options;
    private readonly int _silenceFlushSamples;
    private readonly int _maxUtteranceSamples;
    private readonly int _minUtteranceSamples;

    private float[] _speechBuffer;
    private int _speechLength;

    private float[] _pendingSilenceBuffer;
    private int _pendingSilenceLength;

    private int _trailingSilenceSamples;
    private bool _inSpeech;

    public DynamicVadChunker(VadChunkingOptions? options = null)
    {
        _options = options ?? new VadChunkingOptions();
        _options.Validate();

        _silenceFlushSamples = _options.SilenceFlushSamples;
        _maxUtteranceSamples = _options.MaxUtteranceSamples;
        _minUtteranceSamples = _options.MinUtteranceSamples;

        _speechBuffer = new float[Math.Min(_maxUtteranceSamples, _options.SampleRateHz)];
        _pendingSilenceBuffer = new float[Math.Max(1, _silenceFlushSamples)];
    }

    public int BufferedSampleCount => _speechLength;
    public bool IsInSpeech => _inSpeech;

    public IReadOnlyList<float[]> ProcessFrame(ReadOnlySpan<float> samples16kMono, IVadEngine vadEngine)
    {
        ArgumentNullException.ThrowIfNull(vadEngine);

        if (samples16kMono.IsEmpty)
        {
            return [];
        }

        var isSpeech = vadEngine.IsSpeechDetected(samples16kMono);
        List<float[]>? emitted = null;

        if (isSpeech)
        {
            _inSpeech = true;
            _trailingSilenceSamples = 0;

            if (_pendingSilenceLength > 0)
            {
                AppendAndForceSplitIfNeeded(_pendingSilenceBuffer.AsSpan(0, _pendingSilenceLength), ref emitted);
                _pendingSilenceLength = 0;
            }

            AppendAndForceSplitIfNeeded(samples16kMono, ref emitted);
            return emitted is null ? [] : emitted;
        }

        if (!_inSpeech)
        {
            return [];
        }

        _trailingSilenceSamples += samples16kMono.Length;

        if (_trailingSilenceSamples >= _silenceFlushSamples)
        {
            if (_speechLength >= _minUtteranceSamples)
            {
                var chunk = new float[_speechLength];
                _speechBuffer.AsSpan(0, _speechLength).CopyTo(chunk);
                emitted = [chunk];
            }

            ClearInternalState();
            return emitted is null ? [] : emitted;
        }

        // Preserve brief inter-word pause (< SilenceFlushMs) so it merges naturally if speech resumes.
        var remainingCapacity = _pendingSilenceBuffer.Length - _pendingSilenceLength;
        if (remainingCapacity > 0)
        {
            var copyCount = Math.Min(remainingCapacity, samples16kMono.Length);
            samples16kMono[..copyCount].CopyTo(_pendingSilenceBuffer.AsSpan(_pendingSilenceLength, copyCount));
            _pendingSilenceLength += copyCount;
        }

        return [];
    }

    public void Reset(IVadEngine? vadEngine = null)
    {
        ClearInternalState();
        vadEngine?.Reset();
    }

    private void AppendAndForceSplitIfNeeded(ReadOnlySpan<float> source, ref List<float[]>? emitted)
    {
        var offset = 0;
        while (offset < source.Length)
        {
            var spaceUntilMax = _maxUtteranceSamples - _speechLength;
            var toCopy = Math.Min(spaceUntilMax, source.Length - offset);

            EnsureSpeechCapacity(_speechLength + toCopy);
            source.Slice(offset, toCopy).CopyTo(_speechBuffer.AsSpan(_speechLength, toCopy));
            _speechLength += toCopy;
            offset += toCopy;

            if (_speechLength >= _maxUtteranceSamples)
            {
                var chunk = new float[_maxUtteranceSamples];
                _speechBuffer.AsSpan(0, _maxUtteranceSamples).CopyTo(chunk);
                emitted ??= [];
                emitted.Add(chunk);

                _speechLength = 0;
                _trailingSilenceSamples = 0;
                _pendingSilenceLength = 0;
                _inSpeech = offset < source.Length;
            }
        }
    }

    private void EnsureSpeechCapacity(int required)
    {
        if (required <= _speechBuffer.Length)
        {
            return;
        }

        var nextSize = Math.Min(_maxUtteranceSamples, Math.Max(required, _speechBuffer.Length * 2));
        Array.Resize(ref _speechBuffer, nextSize);
    }

    private void ClearInternalState()
    {
        _speechLength = 0;
        _pendingSilenceLength = 0;
        _trailingSilenceSamples = 0;
        _inSpeech = false;
    }
}
