using System.Text.RegularExpressions;
using GalaxyLiveSubtitle.Core.Abstractions;

namespace GalaxyLiveSubtitle.Core.Inference;

public enum DetectedLanguage
{
    Unknown = 0,
    Ko,
    En,
    Ja,
    Zh,
    Yue
}

public sealed record ParsedTranscription(
    DetectedLanguage Language,
    string CleanText,
    bool RequiresTranslation);

public static partial class SenseVoiceOutputParser
{
    private const double UnknownLanguageHangulThreshold = 0.30;

    [GeneratedRegex(@"<\|([^|<>]+)\|>")]
    private static partial Regex ControlTagRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    public static ParsedTranscription Parse(SttTranscriptionResult result)
        => Parse(result, SpokenLanguageHint.Auto);

    public static ParsedTranscription Parse(SttTranscriptionResult result, SpokenLanguageHint languageHint)
    {
        ArgumentNullException.ThrowIfNull(result);

        var rawText = result.RawText ?? string.Empty;

        DetectedLanguage language;
        if (languageHint != SpokenLanguageHint.Auto)
        {
            language = MapLanguageHint(languageHint);
        }
        else
        {
            // Prefer explicit language tag embedded in RawText (SenseVoice native output),
            // falling back to metadata DetectedLanguageTag when absent.
            language = ExtractLanguageFromRawText(rawText);
            if (language == DetectedLanguage.Unknown)
            {
                language = ParseLanguageTag(result.DetectedLanguageTag);
            }
        }

        var stripped = ControlTagRegex().Replace(rawText, " ");
        var cleanText = WhitespaceRegex().Replace(stripped, " ").Trim();

        var requiresTranslation = ShouldTranslate(language, cleanText);
        return new ParsedTranscription(language, cleanText, requiresTranslation);
    }

    public static IReadOnlyList<string> ExtractControlTags(string? rawText)
    {
        if (string.IsNullOrEmpty(rawText))
        {
            return [];
        }

        var matches = ControlTagRegex().Matches(rawText);
        if (matches.Count == 0)
        {
            return [];
        }

        var tags = new List<string>(matches.Count);
        foreach (Match match in matches)
        {
            var value = match.Groups[1].Value.Trim();
            if (value.Length > 0)
            {
                tags.Add(value);
            }
        }

        return tags;
    }

    private static DetectedLanguage MapLanguageHint(SpokenLanguageHint hint) => hint switch
    {
        SpokenLanguageHint.En => DetectedLanguage.En,
        SpokenLanguageHint.Ja => DetectedLanguage.Ja,
        SpokenLanguageHint.Zh => DetectedLanguage.Zh,
        SpokenLanguageHint.Ko => DetectedLanguage.Ko,
        _ => DetectedLanguage.Unknown
    };

    public static string? TryExtractLanguageTagFromTokens(IEnumerable<string>? tokens)
    {
        if (tokens is null)
        {
            return null;
        }

        foreach (var token in tokens)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                continue;
            }

            if (ParseLanguageTag(token) != DetectedLanguage.Unknown)
            {
                return token.Trim();
            }
        }

        return null;
    }

    public static DetectedLanguage ParseLanguageTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return DetectedLanguage.Unknown;
        }

        var normalized = tag.Trim();
        if (normalized.StartsWith("<|", StringComparison.Ordinal) &&
            normalized.EndsWith("|>", StringComparison.Ordinal) &&
            normalized.Length > 4)
        {
            normalized = normalized[2..^2].Trim();
        }

        return normalized.ToLowerInvariant() switch
        {
            "ko" or "kor" or "korean" => DetectedLanguage.Ko,
            "en" or "eng" or "english" => DetectedLanguage.En,
            "ja" or "jp" or "jpn" or "japanese" => DetectedLanguage.Ja,
            "zh" or "zho" or "chinese" => DetectedLanguage.Zh,
            "yue" or "cantonese" => DetectedLanguage.Yue,
            _ => DetectedLanguage.Unknown
        };
    }

    private static DetectedLanguage ExtractLanguageFromRawText(string rawText)
    {
        if (string.IsNullOrEmpty(rawText))
        {
            return DetectedLanguage.Unknown;
        }

        foreach (Match match in ControlTagRegex().Matches(rawText))
        {
            var candidate = ParseLanguageTag(match.Groups[1].Value);
            if (candidate != DetectedLanguage.Unknown)
            {
                return candidate;
            }
        }

        return DetectedLanguage.Unknown;
    }

    private static bool ShouldTranslate(DetectedLanguage language, string cleanText)
    {
        if (string.IsNullOrWhiteSpace(cleanText))
        {
            return false;
        }

        if (language == DetectedLanguage.Ko)
        {
            return false;
        }

        if (language is DetectedLanguage.En or DetectedLanguage.Ja or DetectedLanguage.Zh or DetectedLanguage.Yue)
        {
            return true;
        }

        // Unknown language tag: route consistently using Unicode script ratio.
        var hangulCount = 0;
        var foreignLetterCount = 0;

        foreach (var ch in cleanText)
        {
            if (IsHangul(ch))
            {
                hangulCount++;
            }
            else if (IsForeignScriptLetter(ch))
            {
                foreignLetterCount++;
            }
        }

        var totalLetters = hangulCount + foreignLetterCount;
        if (totalLetters == 0 || foreignLetterCount == 0)
        {
            return false;
        }

        var hangulRatio = (double)hangulCount / totalLetters;
        return hangulRatio < UnknownLanguageHangulThreshold;
    }

    private static bool IsHangul(char ch)
        => ch is (>= '\uAC00' and <= '\uD7A3')
            or (>= '\u1100' and <= '\u11FF')
            or (>= '\u3130' and <= '\u318F');

    private static bool IsForeignScriptLetter(char ch)
        => ch is (>= 'A' and <= 'Z')
            or (>= 'a' and <= 'z')
            or (>= '\u3040' and <= '\u30FF') // Hiragana + Katakana
            or (>= '\u4E00' and <= '\u9FFF'); // CJK Unified Ideographs
}
