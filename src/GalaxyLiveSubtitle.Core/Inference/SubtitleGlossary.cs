using System.Text;
using System.Text.RegularExpressions;

namespace GalaxyLiveSubtitle.Core.Inference;

public sealed record GlossaryEntry(string SourceTerm, string TargetTerm);

/// <summary>
/// User-defined term glossary parsed from line-delimited <c>Source=Target</c> pairs.
/// Provides both deterministic post-translation replacement and a compact LLM prompt hint block.
/// </summary>
public sealed class SubtitleGlossary
{
    public static SubtitleGlossary Empty { get; } = new([]);

    private readonly (GlossaryEntry Entry, Regex Pattern)[] _compiledRules;

    private SubtitleGlossary(IReadOnlyList<GlossaryEntry> entries)
    {
        Entries = entries;
        _compiledRules = entries
            .Select(static e => (e, BuildMatcher(e.SourceTerm)))
            .ToArray();
    }

    public IReadOnlyList<GlossaryEntry> Entries { get; }

    public bool IsEmpty => Entries.Count == 0;

    public static SubtitleGlossary Parse(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return Empty;
        }

        var map = new Dictionary<string, GlossaryEntry>(StringComparer.OrdinalIgnoreCase);
        var lines = rawText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 ||
                line.StartsWith('#') ||
                line.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            var separatorIdx = line.IndexOf('=');
            if (separatorIdx <= 0 || separatorIdx >= line.Length - 1)
            {
                continue;
            }

            var source = line[..separatorIdx].Trim();
            var target = line[(separatorIdx + 1)..].Trim();
            if (source.Length == 0 || target.Length == 0)
            {
                continue;
            }

            map[source] = new GlossaryEntry(source, target);
        }

        if (map.Count == 0)
        {
            return Empty;
        }

        var ordered = map.Values
            .OrderByDescending(static e => e.SourceTerm.Length)
            .ThenBy(static e => e.SourceTerm, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new SubtitleGlossary(ordered);
    }

    public string Apply(string text)
    {
        if (IsEmpty || string.IsNullOrEmpty(text))
        {
            return text;
        }

        var result = text;
        foreach (var (entry, pattern) in _compiledRules)
        {
            var replacement = entry.TargetTerm.Replace("$", "$$", StringComparison.Ordinal);
            result = pattern.Replace(result, replacement);
        }

        return result;
    }

    public string FormatPromptHint()
    {
        if (IsEmpty)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(Entries.Count * 32 + 48);
        sb.AppendLine("Glossary (always use these exact translations):");
        foreach (var entry in Entries)
        {
            sb.Append("- ")
              .Append(entry.SourceTerm)
              .Append(" => ")
              .AppendLine(entry.TargetTerm);
        }

        return sb.ToString();
    }

    private static Regex BuildMatcher(string sourceTerm)
    {
        var escaped = Regex.Escape(sourceTerm);
        var startsAsciiWord = IsAsciiWordChar(sourceTerm[0]);
        var endsAsciiWord = IsAsciiWordChar(sourceTerm[^1]);

        var prefix = startsAsciiWord ? @"(?<![A-Za-z0-9_])" : string.Empty;
        var suffix = endsAsciiWord ? @"(?![A-Za-z0-9_])" : string.Empty;

        return new Regex(
            $"{prefix}{escaped}{suffix}",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    }

    private static bool IsAsciiWordChar(char ch)
        => ch is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_';
}
