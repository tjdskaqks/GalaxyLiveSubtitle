using System.Text;

namespace GalaxyLiveSubtitle.Core.Inference;

/// <summary>
/// Thread-safe O(1) bounded LRU cache for normalized repeated subtitle phrases using .NET 11 BCL
/// <see cref="OrderedDictionary{TKey, TValue}"/> and <see cref="Lock"/> with zero external dependencies.
/// </summary>
public sealed class TranslationLruCache
{
    public const int DefaultCapacity = 512;

    private readonly OrderedDictionary<string, string> _entries;
    private readonly Lock _lock = new();
    private long _hits;
    private long _misses;

    public TranslationLruCache(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        Capacity = capacity;
        _entries = new OrderedDictionary<string, string>(Math.Min(capacity, 64), StringComparer.Ordinal);
    }

    public int Capacity { get; }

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

    public long Hits => Volatile.Read(ref _hits);

    public long Misses => Volatile.Read(ref _misses);

    public bool TryGet(
        DetectedLanguage language,
        string sourceText,
        out string translated,
        string targetLanguage = "ko")
    {
        var key = BuildKey(language, targetLanguage, sourceText);
        if (key is null)
        {
            Interlocked.Increment(ref _misses);
            translated = string.Empty;
            return false;
        }

        lock (_lock)
        {
            if (_entries.Remove(key, out var cached))
            {
                _entries.Add(key, cached);
                Interlocked.Increment(ref _hits);
                translated = cached;
                return true;
            }
        }

        Interlocked.Increment(ref _misses);
        translated = string.Empty;
        return false;
    }

    public void Set(
        DetectedLanguage language,
        string sourceText,
        string translated,
        string targetLanguage = "ko")
    {
        if (string.IsNullOrWhiteSpace(translated))
        {
            return;
        }

        var key = BuildKey(language, targetLanguage, sourceText);
        if (key is null)
        {
            return;
        }

        var trimmed = translated.Trim();
        lock (_lock)
        {
            _entries.Remove(key);
            if (_entries.Count >= Capacity)
            {
                _entries.RemoveAt(0);
            }

            _entries.Add(key, trimmed);
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _entries.Clear();
        }
    }

    public static string NormalizeSourceText(string? sourceText)
    {
        if (string.IsNullOrWhiteSpace(sourceText))
        {
            return string.Empty;
        }

        var span = sourceText.AsSpan().Trim();
        while (!span.IsEmpty && IsTrailingPunctuationOrSpace(span[^1]))
        {
            span = span[..^1];
        }

        if (span.IsEmpty)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(span.Length);
        var prevSpace = false;
        foreach (var ch in span)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(char.ToLowerInvariant(ch));
                prevSpace = false;
            }
        }

        return sb.ToString();
    }

    private static string? BuildKey(DetectedLanguage language, string targetLanguage, string sourceText)
    {
        var normalized = NormalizeSourceText(sourceText);
        if (normalized.Length == 0)
        {
            return null;
        }

        var target = string.IsNullOrWhiteSpace(targetLanguage) ? "ko" : targetLanguage.Trim().ToLowerInvariant();
        return $"{(int)language}|{target}|{normalized}";
    }

    private static bool IsTrailingPunctuationOrSpace(char ch)
        => char.IsWhiteSpace(ch) || ch is '.' or '!' or '?' or '。' or '！' or '？';
}
