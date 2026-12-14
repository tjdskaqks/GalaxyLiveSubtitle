using System.Text;
using System.Text.RegularExpressions;

namespace GalaxyLiveSubtitle.Core.Inference;

public sealed record SubtitleFilterOptions(
    bool SuppressHallucinations = true,
    bool ShowSoundEventLabels = true,
    bool MaskProfanity = false)
{
    public static SubtitleFilterOptions Default { get; } = new();
}

public sealed record SubtitleFilterResult(
    string Text,
    bool IsSuppressed,
    bool IsSoundEventOnly);

/// <summary>
/// Filters non-speech sound events, silence/BGM hallucinations, runaway repetitions, and optional profanity.
/// </summary>
public static class SubtitleTextFilter
{
    private static readonly HashSet<string> KnownHallucinations = new(StringComparer.OrdinalIgnoreCase)
    {
        "thank you for watching",
        "thanks for watching",
        "thank you very much for watching",
        "thanks for listening",
        "thank you for listening",
        "please subscribe",
        "subscribe to my channel",
        "like and subscribe",
        "see you next time",
        "see you in the next video",
        "subtitles by",
        "translated by",
        "amara.org",
        "captioning provided by",
        "자막 제공",
        "자막제공",
        "시청해 주셔서 감사합니다",
        "시청해주셔서 감사합니다",
        "구독과 좋아요",
        "구독과 좋아요 부탁드립니다",
        "mbc 뉴스",
        "kbs 뉴스",
        "sbs 뉴스",
        "ytn 뉴스",
        "이덕영입니다",
        "다음 영상에서 만나요",
        "ご視聴ありがとうございました",
        "チャンネル登録お願いします",
        "字幕提供",
        "感谢观看",
        "谢谢观看",
        "请订阅",
        "字幕由"
    };

    private static readonly string[] KoreanProfanities =
    [
        "개새끼",
        "미친놈",
        "미친년",
        "씨발",
        "시발",
        "병신",
        "지랄",
        "존나",
        "새끼",
        "좆"
    ];

    private static readonly Regex RepeatedSingleCharRegex = new(
        @"(.)\1{5,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex RepeatedShortPatternRegex = new(
        @"(.{2,4})\1{3,}",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex RepeatedWordRegex = new(
        @"\b(\S+)(?:\s+\1){4,}\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex EnglishProfanityRegex = new(
        @"\b(fuck|fucking|shit|bitch|asshole|bastard|damn)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static SubtitleFilterResult FilterSttOutput(
        string? rawText,
        string? cleanText,
        SubtitleFilterOptions? options = null)
    {
        var opts = options ?? SubtitleFilterOptions.Default;
        var trimmed = cleanText?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(trimmed))
        {
            var soundLabels = ExtractSoundEventLabels(rawText);
            if (soundLabels.Count == 0)
            {
                return new SubtitleFilterResult(string.Empty, IsSuppressed: true, IsSoundEventOnly: false);
            }

            return opts.ShowSoundEventLabels
                ? new SubtitleFilterResult(string.Join(" ", soundLabels), IsSuppressed: false, IsSoundEventOnly: true)
                : new SubtitleFilterResult(string.Empty, IsSuppressed: true, IsSoundEventOnly: true);
        }

        if (opts.SuppressHallucinations && IsHallucinationOrRepetition(trimmed))
        {
            return new SubtitleFilterResult(string.Empty, IsSuppressed: true, IsSoundEventOnly: false);
        }

        var output = opts.MaskProfanity ? MaskProfanity(trimmed) : trimmed;
        return new SubtitleFilterResult(output, IsSuppressed: false, IsSoundEventOnly: false);
    }

    public static SubtitleFilterResult FilterTranslatedOutput(
        string? translatedText,
        SubtitleFilterOptions? options = null)
    {
        var opts = options ?? SubtitleFilterOptions.Default;
        var trimmed = translatedText?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return new SubtitleFilterResult(string.Empty, IsSuppressed: true, IsSoundEventOnly: false);
        }

        if (opts.SuppressHallucinations && IsHallucinationOrRepetition(trimmed))
        {
            return new SubtitleFilterResult(string.Empty, IsSuppressed: true, IsSoundEventOnly: false);
        }

        var output = opts.MaskProfanity ? MaskProfanity(trimmed) : trimmed;
        return new SubtitleFilterResult(output, IsSuppressed: false, IsSoundEventOnly: false);
    }

    public static string MaskProfanity(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var masked = EnglishProfanityRegex.Replace(text, static match => MaskWordMiddle(match.Value));

        foreach (var word in KoreanProfanities)
        {
            if (masked.Contains(word, StringComparison.Ordinal))
            {
                masked = masked.Replace(word, MaskWordMiddle(word), StringComparison.Ordinal);
            }
        }

        return masked;
    }

    private static List<string> ExtractSoundEventLabels(string? rawText)
    {
        var labels = new List<string>(2);
        if (string.IsNullOrEmpty(rawText))
        {
            return labels;
        }

        foreach (var tag in SenseVoiceOutputParser.ExtractControlTags(rawText))
        {
            var label = tag.ToLowerInvariant() switch
            {
                "music" or "bgm" => "[음악]",
                "laughter" => "[웃음]",
                "applause" => "[박수]",
                "crying" => "[울음]",
                "sneeze" => "[재채기]",
                "cough" => "[기침]",
                _ => null
            };

            if (label is not null && !labels.Contains(label))
            {
                labels.Add(label);
            }
        }

        return labels;
    }

    private static bool IsHallucinationOrRepetition(string text)
    {
        var normalized = NormalizeForHallucinationCheck(text);
        if (normalized.Length == 0)
        {
            return true;
        }

        if (KnownHallucinations.Contains(normalized))
        {
            return true;
        }

        if (RepeatedSingleCharRegex.IsMatch(text) ||
            RepeatedWordRegex.IsMatch(text) ||
            RepeatedShortPatternRegex.IsMatch(text))
        {
            return true;
        }

        return false;
    }

    private static string NormalizeForHallucinationCheck(string text)
    {
        var sb = new StringBuilder(text.Length);
        var lastWasSpace = false;

        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }

                continue;
            }

            if (ch is '.' or '!' or '?' or ',' or '~' or '…' or '。' or '！' or '？' or '"' or '\'')
            {
                continue;
            }

            sb.Append(char.ToLowerInvariant(ch));
            lastWasSpace = false;
        }

        return sb.ToString().Trim();
    }

    private static string MaskWordMiddle(string word)
    {
        if (word.Length <= 1)
        {
            return "*";
        }

        if (word.Length == 2)
        {
            return string.Concat(word[0], '*');
        }

        return string.Concat(
            word[0],
            new string('*', word.Length - 2),
            word[^1]);
    }
}
