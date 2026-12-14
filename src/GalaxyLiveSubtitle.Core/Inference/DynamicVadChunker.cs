using System.Buffers;
using CommunityToolkit.HighPerformance.Buffers;
using GalaxyLiveSubtitle.Core.Abstractions;

namespace GalaxyLiveSubtitle.Core.Inference;

public sealed record VadChunkingOptions(
    int SampleRateHz = 16_000,
    int SilenceFlushMs = 350,
    int MaxUtteranceMs = 4_500,
    int MinUtteranceMs = 180,
    int PreRollMs = 320,
    int SplitOverlapMs = 0)
{
    public int SilenceFlushSamples => (int)((long)SampleRateHz * SilenceFlushMs / 1_000L);
    public int MaxUtteranceSamples => (int)((long)SampleRateHz * MaxUtteranceMs / 1_000L);
    public int MinUtteranceSamples => (int)((long)SampleRateHz * MinUtteranceMs / 1_000L);
    public int PreRollSamples => (int)((long)SampleRateHz * PreRollMs / 1_000L);
    public int SplitOverlapSamples => (int)((long)SampleRateHz * SplitOverlapMs / 1_000L);

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(SampleRateHz);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(SilenceFlushMs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxUtteranceMs);
        ArgumentOutOfRangeException.ThrowIfNegative(MinUtteranceMs);
        ArgumentOutOfRangeException.ThrowIfNegative(PreRollMs);
        ArgumentOutOfRangeException.ThrowIfNegative(SplitOverlapMs);

        if (MinUtteranceMs > MaxUtteranceMs)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MinUtteranceMs),
                MinUtteranceMs,
                $"MinUtteranceMs ({MinUtteranceMs}) cannot exceed MaxUtteranceMs ({MaxUtteranceMs}).");
        }

        if (SplitOverlapMs >= MaxUtteranceMs)
        {
            throw new ArgumentOutOfRangeException(
                nameof(SplitOverlapMs),
                SplitOverlapMs,
                $"SplitOverlapMs ({SplitOverlapMs}) must be smaller than MaxUtteranceMs ({MaxUtteranceMs}).");
        }
    }
}

public sealed class DynamicVadChunker : IDisposable
{
    private readonly int _silenceFlushSamples;
    private readonly int _maxUtteranceSamples;
    private readonly int _minUtteranceSamples;
    private readonly int _splitOverlapSamples;

    private readonly ArrayPoolBufferWriter<float> _speechWriter;
    private readonly float[] _pendingSilenceBuffer;
    private readonly float[] _preRollRingBuffer;
    private int _preRollWriteIndex;
    private int _preRollCount;
    private int _pendingSilenceLength;

    private int _trailingSilenceSamples;
    private bool _inSpeech;

    public DynamicVadChunker(VadChunkingOptions? options = null)
    {
        var opts = options ?? new VadChunkingOptions();
        opts.Validate();

        _silenceFlushSamples = opts.SilenceFlushSamples;
        _maxUtteranceSamples = opts.MaxUtteranceSamples;
        _minUtteranceSamples = opts.MinUtteranceSamples;
        _splitOverlapSamples = opts.SplitOverlapSamples;

        _speechWriter = new ArrayPoolBufferWriter<float>(Math.Min(_maxUtteranceSamples, opts.SampleRateHz));
        _pendingSilenceBuffer = new float[Math.Max(1, _silenceFlushSamples)];
        _preRollRingBuffer = opts.PreRollSamples > 0 ? new float[opts.PreRollSamples] : [];
    }

    public int BufferedSampleCount => _speechWriter.WrittenCount;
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
            if (!_inSpeech && _preRollCount > 0)
            {
                FlushPreRollIntoSpeech(ref emitted);
            }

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
            WritePreRoll(samples16kMono);
            return [];
        }

        _trailingSilenceSamples += samples16kMono.Length;

        if (_trailingSilenceSamples >= _silenceFlushSamples)
        {
            if (_speechWriter.WrittenCount >= _minUtteranceSamples)
            {
                emitted = [_speechWriter.WrittenSpan.ToArray()];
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

    public void Dispose()
    {
        _speechWriter.Dispose();
    }

    private void WritePreRoll(ReadOnlySpan<float> samples)
    {
        var capacity = _preRollRingBuffer.Length;
        if (capacity == 0 || samples.IsEmpty)
        {
            return;
        }

        if (samples.Length >= capacity)
        {
            samples[^capacity..].CopyTo(_preRollRingBuffer);
            _preRollWriteIndex = 0;
            _preRollCount = capacity;
            return;
        }

        var firstPart = Math.Min(samples.Length, capacity - _preRollWriteIndex);
        samples[..firstPart].CopyTo(_preRollRingBuffer.AsSpan(_preRollWriteIndex, firstPart));

        var secondPart = samples.Length - firstPart;
        if (secondPart > 0)
        {
            samples[firstPart..].CopyTo(_preRollRingBuffer.AsSpan(0, secondPart));
        }

        _preRollWriteIndex = (_preRollWriteIndex + samples.Length) % capacity;
        _preRollCount = Math.Min(capacity, _preRollCount + samples.Length);
    }

    private void FlushPreRollIntoSpeech(ref List<float[]>? emitted)
    {
        var capacity = _preRollRingBuffer.Length;
        if (capacity == 0 || _preRollCount == 0)
        {
            return;
        }

        var startIndex = (_preRollWriteIndex - _preRollCount + capacity) % capacity;
        var firstPart = Math.Min(_preRollCount, capacity - startIndex);
        AppendAndForceSplitIfNeeded(_preRollRingBuffer.AsSpan(startIndex, firstPart), ref emitted);

        var secondPart = _preRollCount - firstPart;
        if (secondPart > 0)
        {
            AppendAndForceSplitIfNeeded(_preRollRingBuffer.AsSpan(0, secondPart), ref emitted);
        }

        _preRollWriteIndex = 0;
        _preRollCount = 0;
    }

    private void AppendAndForceSplitIfNeeded(ReadOnlySpan<float> source, ref List<float[]>? emitted)
    {
        var offset = 0;
        while (offset < source.Length)
        {
            var spaceUntilMax = _maxUtteranceSamples - _speechWriter.WrittenCount;
            var toCopy = Math.Min(spaceUntilMax, source.Length - offset);

            _speechWriter.Write(source.Slice(offset, toCopy));
            offset += toCopy;

            if (_speechWriter.WrittenCount >= _maxUtteranceSamples)
            {
                var fullChunk = _speechWriter.WrittenSpan[.._maxUtteranceSamples].ToArray();
                emitted ??= [];
                emitted.Add(fullChunk);

                _speechWriter.Clear();
                _trailingSilenceSamples = 0;
                _pendingSilenceLength = 0;

                if (_splitOverlapSamples > 0)
                {
                    var overlapLen = Math.Min(_splitOverlapSamples, fullChunk.Length);
                    _speechWriter.Write(fullChunk.AsSpan(fullChunk.Length - overlapLen, overlapLen));
                    _inSpeech = true;
                }
                else
                {
                    _inSpeech = offset < source.Length;
                }
            }
        }
    }

    private void ClearInternalState()
    {
        _speechWriter.Clear();
        _pendingSilenceLength = 0;
        _trailingSilenceSamples = 0;
        _preRollWriteIndex = 0;
        _preRollCount = 0;
        _inSpeech = false;
    }
}
