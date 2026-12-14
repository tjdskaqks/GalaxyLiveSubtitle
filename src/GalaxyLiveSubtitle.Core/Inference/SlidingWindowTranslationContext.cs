using System.Text;

namespace GalaxyLiveSubtitle.Core.Inference;

public sealed record TranslationHistoryEntry(
    string SourceText,
    string TranslatedKorean);

public sealed class SlidingWindowTranslationContext
{
    public const string DefaultPromptTemplate =
        "<|im_start|>system\n" +
        "You are a real-time video subtitle translator. Translate the spoken {source_lang} line into natural, concise Korean subtitles. Output ONLY the Korean translation with no notes or explanations.\n" +
        "{context_block}<|im_end|>\n" +
        "<|im_start|>user\n" +
        "{source_text}<|im_end|>\n" +
        "<|im_start|>assistant\n";

    private readonly Lock _lock = new();
    private readonly Queue<TranslationHistoryEntry> _entries;

    public SlidingWindowTranslationContext(int maxSentences = 2)
    {
        if (maxSentences is < 1 or > 2)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxSentences),
                maxSentences,
                "Sliding window context must retain between 1 and 2 sentences to prevent KV-cache/memory bloat.");
        }

        MaxSentences = maxSentences;
        _entries = new Queue<TranslationHistoryEntry>(maxSentences + 1);
    }

    public int MaxSentences { get; }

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

    public IReadOnlyList<TranslationHistoryEntry> Entries
    {
        get
        {
            lock (_lock)
            {
                return [.. _entries];
            }
        }
    }

    public void Add(string sourceText, string translatedKorean)
    {
        if (string.IsNullOrWhiteSpace(sourceText) || string.IsNullOrWhiteSpace(translatedKorean))
        {
            return;
        }

        var entry = new TranslationHistoryEntry(sourceText.Trim(), translatedKorean.Trim());
        lock (_lock)
        {
            _entries.Enqueue(entry);
            while (_entries.Count > MaxSentences)
            {
                _entries.Dequeue();
            }
        }
    }

    public string BuildPrompt(string promptTemplate, DetectedLanguage sourceLanguage, string sourceText)
        => BuildPrompt(promptTemplate, sourceLanguage, sourceText, glossaryHintBlock: null, maxContextSentences: null);

    public string BuildPrompt(
        string promptTemplate,
        DetectedLanguage sourceLanguage,
        string sourceText,
        string? glossaryHintBlock,
        int? maxContextSentences = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(promptTemplate);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceText);

        var sourceLanguageName = ToLanguageDisplayName(sourceLanguage);
        var contextBlock = BuildContextBlock(maxContextSentences);
        var combinedBlock = string.IsNullOrEmpty(glossaryHintBlock)
            ? contextBlock
            : string.Concat(glossaryHintBlock, contextBlock);

        return promptTemplate
            .Replace("{source_lang}", sourceLanguageName, StringComparison.Ordinal)
            .Replace("{context_block}", combinedBlock, StringComparison.Ordinal)
            .Replace("{source_text}", sourceText.Trim(), StringComparison.Ordinal);
    }

    public void Clear()
    {
        lock (_lock)
        {
            _entries.Clear();
        }
    }

    public static string ToLanguageDisplayName(DetectedLanguage language) => language switch
    {
        DetectedLanguage.En => "English",
        DetectedLanguage.Ja => "Japanese",
        DetectedLanguage.Zh => "Chinese",
        DetectedLanguage.Yue => "Cantonese",
        DetectedLanguage.Ko => "Korean",
        _ => "foreign language"
    };

    private string BuildContextBlock(int? maxContextSentences)
    {
        var limit = maxContextSentences ?? MaxSentences;
        if (limit <= 0)
        {
            return string.Empty;
        }

        TranslationHistoryEntry[] snapshot;
        lock (_lock)
        {
            if (_entries.Count == 0)
            {
                return string.Empty;
            }

            if (_entries.Count <= limit)
            {
                snapshot = [.. _entries];
            }
            else
            {
                snapshot = _entries.Skip(_entries.Count - limit).ToArray();
            }
        }

        var sb = new StringBuilder(128);
        sb.AppendLine("Recent subtitle context:");
        foreach (var entry in snapshot)
        {
            sb.Append("- ")
              .Append(entry.SourceText)
              .Append(" => ")
              .AppendLine(entry.TranslatedKorean);
        }

        return sb.ToString();
    }
}
