using GalaxyLiveSubtitle.Core.Inference;
using GalaxyLiveSubtitle.Core.Transcript;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Transcript;

public sealed class SubtitleHistoryAndExporterTests
{
    [Fact]
    public void HistoryStore_EnforcesRingBufferCapacity_AndEvictsOldestEntries()
    {
        var store = new SubtitleHistoryStore(maxEntries: 3);

        for (var i = 1; i <= 5; i++)
        {
            store.Record(
                sourceLanguage: DetectedLanguage.En,
                sourceText: $"Line {i}",
                translatedKoreanText: $"번역 {i}",
                startOffset: TimeSpan.FromSeconds(i * 4));
        }

        Assert.Equal(3, store.Count);
        var snapshot = store.GetSnapshot();
        Assert.Equal(3, snapshot.Count);
        Assert.Equal(["Line 3", "Line 4", "Line 5"], snapshot.Select(e => e.SourceText ?? string.Empty).ToArray());
        Assert.Equal(["번역 3", "번역 4", "번역 5"], snapshot.Select(e => e.TranslatedKoreanText ?? string.Empty).ToArray());
    }

    [Fact]
    public void HistoryStore_ClampsPreviousEndOffset_WhenNextUtteranceStartsEarlier()
    {
        var store = new SubtitleHistoryStore();

        store.Record(
            DetectedLanguage.En,
            sourceText: "First sentence",
            translatedKoreanText: "첫 번째 문장",
            startOffset: TimeSpan.FromSeconds(1));

        store.Record(
            DetectedLanguage.En,
            sourceText: "Second sentence",
            translatedKoreanText: "두 번째 문장",
            startOffset: TimeSpan.FromSeconds(2.2));

        var snapshot = store.GetSnapshot();
        Assert.Equal(2, snapshot.Count);
        Assert.Equal(TimeSpan.FromSeconds(1), snapshot[0].StartOffset);
        Assert.Equal(TimeSpan.FromSeconds(2.2), snapshot[0].EndOffset);
        Assert.Equal(TimeSpan.FromSeconds(2.2), snapshot[1].StartOffset);
        Assert.Equal(TimeSpan.FromSeconds(5.7), snapshot[1].EndOffset);
    }

    [Fact]
    public void HistoryStore_RaisesChangedEvent_OnRecordAndClear()
    {
        var store = new SubtitleHistoryStore();
        var changedCount = 0;
        store.Changed += (_, _) => Interlocked.Increment(ref changedCount);

        store.Record(DetectedLanguage.Ko, null, "안녕하세요", TimeSpan.FromSeconds(1));
        Assert.Equal(1, changedCount);
        Assert.Equal(1, store.Count);

        store.Clear();
        Assert.Equal(2, changedCount);
        Assert.Equal(0, store.Count);
        Assert.Empty(store.GetSnapshot());
    }

    [Fact]
    public async Task HistoryStore_IsThreadSafeUnderConcurrentWrites()
    {
        var store = new SubtitleHistoryStore(maxEntries: 500);
        var tasks = Enumerable.Range(0, 8)
            .Select(worker => Task.Run(() =>
            {
                for (var i = 0; i < 80; i++)
                {
                    store.Record(
                        DetectedLanguage.En,
                        $"w{worker}-{i}",
                        $"번역-{worker}-{i}",
                        TimeSpan.FromMilliseconds((worker * 100 + i) * 100));
                }
            }));

        await Task.WhenAll(tasks);

        Assert.Equal(500, store.Count);
        Assert.Equal(500, store.GetSnapshot().Count);
    }

    [Fact]
    public void HistoryStore_InvalidMaxEntries_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SubtitleHistoryStore(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SubtitleHistoryStore(-10));
    }

    [Fact]
    public void ExportSrt_FormatsStandardSubRipWithCommaMillisecondsAndBilingualLines()
    {
        var entries = new[]
        {
            new SubtitleTranscriptEntry(
                Id: 1,
                StartOffset: TimeSpan.FromMilliseconds(1_200),
                EndOffset: TimeSpan.FromMilliseconds(4_700),
                SourceLanguage: DetectedLanguage.En,
                SourceText: "Hello world",
                TranslatedKoreanText: "안녕 세상",
                RecordedAtUtc: DateTimeOffset.UtcNow),
            new SubtitleTranscriptEntry(
                Id: 2,
                StartOffset: TimeSpan.FromHours(1) + TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(3) + TimeSpan.FromMilliseconds(45),
                EndOffset: TimeSpan.FromHours(1) + TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(6) + TimeSpan.FromMilliseconds(545),
                SourceLanguage: DetectedLanguage.Ko,
                SourceText: null,
                TranslatedKoreanText: "한국어 단독 자막",
                RecordedAtUtc: DateTimeOffset.UtcNow),
            new SubtitleTranscriptEntry(
                Id: 3,
                StartOffset: TimeSpan.FromSeconds(10),
                EndOffset: TimeSpan.FromSeconds(13.5),
                SourceLanguage: DetectedLanguage.Ja,
                SourceText: "こんにちは",
                TranslatedKoreanText: null,
                RecordedAtUtc: DateTimeOffset.UtcNow)
        };

        var srt = SubtitleTranscriptExporter.ExportSrt(entries);

        var expected =
            "1\n" +
            "00:00:01,200 --> 00:00:04,700\n" +
            "안녕 세상\n" +
            "(Hello world)\n\n" +
            "2\n" +
            "01:02:03,045 --> 01:02:06,545\n" +
            "한국어 단독 자막\n\n" +
            "3\n" +
            "00:00:10,000 --> 00:00:13,500\n" +
            "こんにちは\n\n";

        Assert.Equal(expected, srt);
    }

    [Fact]
    public void ExportBilingualText_FormatsTimestampedLines()
    {
        var entries = new[]
        {
            new SubtitleTranscriptEntry(
                1,
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(4.5),
                DetectedLanguage.En,
                "Good morning",
                "좋은 아침이에요",
                DateTimeOffset.UtcNow),
            new SubtitleTranscriptEntry(
                2,
                TimeSpan.FromSeconds(65),
                TimeSpan.FromSeconds(68.5),
                DetectedLanguage.Ko,
                null,
                "반갑습니다",
                DateTimeOffset.UtcNow),
            new SubtitleTranscriptEntry(
                3,
                TimeSpan.FromSeconds(70),
                TimeSpan.FromSeconds(73.5),
                DetectedLanguage.En,
                "Shadowing line",
                null,
                DateTimeOffset.UtcNow)
        };

        var text = SubtitleTranscriptExporter.ExportBilingualText(entries);

        var expected =
            "[00:00:01] Good morning => 좋은 아침이에요\n" +
            "[00:01:05] 반갑습니다\n" +
            "[00:01:10] Shadowing line";

        Assert.Equal(expected, text);
    }

    [Fact]
    public void Exporters_EmptyEntries_ReturnEmptyString()
    {
        Assert.Equal(string.Empty, SubtitleTranscriptExporter.ExportSrt([]));
        Assert.Equal(string.Empty, SubtitleTranscriptExporter.ExportBilingualText([]));
    }
}
