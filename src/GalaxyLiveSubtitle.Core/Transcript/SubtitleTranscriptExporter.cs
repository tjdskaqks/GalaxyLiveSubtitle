using System.Globalization;
using System.Text;

namespace GalaxyLiveSubtitle.Core.Transcript;

public static class SubtitleTranscriptExporter
{
    public static string ExportSrt(IReadOnlyList<SubtitleTranscriptEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(entries.Count * 96);
        var sequenceNumber = 0;

        foreach (var entry in entries)
        {
            var hasKorean = !string.IsNullOrWhiteSpace(entry.TranslatedKoreanText);
            var hasSource = !string.IsNullOrWhiteSpace(entry.SourceText);
            if (!hasKorean && !hasSource)
            {
                continue;
            }

            sequenceNumber++;
            sb.Append(sequenceNumber.ToString(CultureInfo.InvariantCulture))
              .Append('\n')
              .Append(FormatSrtTimestamp(entry.StartOffset))
              .Append(" --> ")
              .Append(FormatSrtTimestamp(entry.EndOffset))
              .Append('\n');

            if (hasKorean && hasSource && !string.Equals(entry.TranslatedKoreanText, entry.SourceText, StringComparison.Ordinal))
            {
                sb.Append(entry.TranslatedKoreanText!.Trim())
                  .Append('\n')
                  .Append('(')
                  .Append(entry.SourceText!.Trim())
                  .Append(")\n\n");
            }
            else if (hasKorean)
            {
                sb.Append(entry.TranslatedKoreanText!.Trim())
                  .Append("\n\n");
            }
            else
            {
                sb.Append(entry.SourceText!.Trim())
                  .Append("\n\n");
            }
        }

        return sb.ToString();
    }

    public static string ExportBilingualText(IReadOnlyList<SubtitleTranscriptEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(entries.Count * 64);
        var lineCount = 0;

        foreach (var entry in entries)
        {
            var hasKorean = !string.IsNullOrWhiteSpace(entry.TranslatedKoreanText);
            var hasSource = !string.IsNullOrWhiteSpace(entry.SourceText);
            if (!hasKorean && !hasSource)
            {
                continue;
            }

            if (lineCount > 0)
            {
                sb.Append('\n');
            }

            sb.Append('[')
              .Append(FormatBracketTimestamp(entry.StartOffset))
              .Append("] ");

            if (hasKorean && hasSource && !string.Equals(entry.TranslatedKoreanText, entry.SourceText, StringComparison.Ordinal))
            {
                sb.Append(entry.SourceText!.Trim())
                  .Append(" => ")
                  .Append(entry.TranslatedKoreanText!.Trim());
            }
            else if (hasKorean)
            {
                sb.Append(entry.TranslatedKoreanText!.Trim());
            }
            else
            {
                sb.Append(entry.SourceText!.Trim());
            }

            lineCount++;
        }

        return sb.ToString();
    }

    private static string FormatSrtTimestamp(TimeSpan offset)
    {
        var safe = offset < TimeSpan.Zero ? TimeSpan.Zero : offset;
        var totalHours = (int)safe.TotalHours;
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0:00}:{1:00}:{2:00},{3:000}",
            totalHours,
            safe.Minutes,
            safe.Seconds,
            safe.Milliseconds);
    }

    private static string FormatBracketTimestamp(TimeSpan offset)
    {
        var safe = offset < TimeSpan.Zero ? TimeSpan.Zero : offset;
        var totalHours = (int)safe.TotalHours;
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0:00}:{1:00}:{2:00}",
            totalHours,
            safe.Minutes,
            safe.Seconds);
    }
}
