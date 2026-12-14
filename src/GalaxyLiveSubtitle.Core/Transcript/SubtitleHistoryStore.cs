using GalaxyLiveSubtitle.Core.Inference;

namespace GalaxyLiveSubtitle.Core.Transcript;

public sealed record SubtitleTranscriptEntry(
    long Id,
    TimeSpan StartOffset,
    TimeSpan EndOffset,
    DetectedLanguage SourceLanguage,
    string? SourceText,
    string? TranslatedKoreanText,
    DateTimeOffset RecordedAtUtc);

/// <summary>
/// Thread-safe ring buffer retaining recent finalized subtitle entries for live review and export.
/// </summary>
public sealed class SubtitleHistoryStore
{
    public const int DefaultMaxEntries = 500;
    public static readonly TimeSpan DefaultEntryDuration = TimeSpan.FromMilliseconds(3_500);

    private readonly Lock _lock = new();
    private readonly List<SubtitleTranscriptEntry> _entries;
    private long _nextId;

    public SubtitleHistoryStore(int maxEntries = DefaultMaxEntries)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEntries);
        MaxEntries = maxEntries;
        _entries = new List<SubtitleTranscriptEntry>(Math.Min(maxEntries, 64));
    }

    public int MaxEntries { get; }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    public event EventHandler? Changed;

    public SubtitleTranscriptEntry Record(
        DetectedLanguage sourceLanguage,
        string? sourceText,
        string? translatedKoreanText,
        TimeSpan startOffset,
        TimeSpan? endOffset = null,
        DateTimeOffset? recordedAtUtc = null,
        TimeSpan? defaultDuration = null)
    {
        var normalizedStart = startOffset < TimeSpan.Zero ? TimeSpan.Zero : startOffset;
        var duration = defaultDuration ?? DefaultEntryDuration;
        if (duration < TimeSpan.Zero)
        {
            duration = TimeSpan.Zero;
        }

        var normalizedEnd = endOffset ?? (normalizedStart + duration);
        if (normalizedEnd < normalizedStart)
        {
            normalizedEnd = normalizedStart;
        }

        var normalizedSource = string.IsNullOrWhiteSpace(sourceText) ? null : sourceText.Trim();
        var normalizedKorean = string.IsNullOrWhiteSpace(translatedKoreanText) ? null : translatedKoreanText.Trim();

        SubtitleTranscriptEntry entry;
        lock (_lock)
        {
            var id = ++_nextId;
            entry = new SubtitleTranscriptEntry(
                Id: id,
                StartOffset: normalizedStart,
                EndOffset: normalizedEnd,
                SourceLanguage: sourceLanguage,
                SourceText: normalizedSource,
                TranslatedKoreanText: normalizedKorean,
                RecordedAtUtc: recordedAtUtc ?? DateTimeOffset.UtcNow);

            if (_entries.Count > 0)
            {
                var lastIndex = _entries.Count - 1;
                var previous = _entries[lastIndex];
                if (normalizedStart > previous.StartOffset && previous.EndOffset > normalizedStart)
                {
                    _entries[lastIndex] = previous with { EndOffset = normalizedStart };
                }
            }

            if (_entries.Count >= MaxEntries)
            {
                _entries.RemoveAt(0);
            }

            _entries.Add(entry);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return entry;
    }

    public IReadOnlyList<SubtitleTranscriptEntry> GetSnapshot()
    {
        lock (_lock)
        {
            return [.. _entries];
        }
    }

    public void Clear()
    {
        var hadEntries = false;
        lock (_lock)
        {
            if (_entries.Count > 0)
            {
                _entries.Clear();
                hadEntries = true;
            }
        }

        if (hadEntries)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
