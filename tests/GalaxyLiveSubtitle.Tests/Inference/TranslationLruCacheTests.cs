using GalaxyLiveSubtitle.Core.Inference;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Inference;

public sealed class TranslationLruCacheTests
{
    [Theory]
    [InlineData("Wait!", "wait")]
    [InlineData("wait...", "wait")]
    [InlineData("  Wait  ", "wait")]
    [InlineData("WAIT?!", "wait")]
    [InlineData("Hello   world!!", "hello world")]
    [InlineData("ありがとう。", "ありがとう")]
    [InlineData("本当ですか！？", "本当ですか")]
    [InlineData("你好！", "你好")]
    public void NormalizeSourceText_CanonicalizesCaseWhitespaceAndTrailingPunctuation(string input, string expected)
    {
        Assert.Equal(expected, TranslationLruCache.NormalizeSourceText(input));
    }

    [Fact]
    public void TryGet_HitsNormalizedVariantsOfRepeatedDialogue_AndTracksStats()
    {
        var cache = new TranslationLruCache(capacity: 16);
        cache.Set(DetectedLanguage.En, "Wait!", "잠깐만요!");

        Assert.True(cache.TryGet(DetectedLanguage.En, "wait...", out var hit1));
        Assert.Equal("잠깐만요!", hit1);

        Assert.True(cache.TryGet(DetectedLanguage.En, "  Wait  ", out var hit2));
        Assert.Equal("잠깐만요!", hit2);

        Assert.False(cache.TryGet(DetectedLanguage.Ja, "Wait!", out _)); // language isolation
        Assert.False(cache.TryGet(DetectedLanguage.En, "Different line", out _));

        Assert.Equal(1, cache.Count);
        Assert.Equal(2, cache.Hits);
        Assert.Equal(2, cache.Misses);
    }

    [Fact]
    public void Set_EvictsLeastRecentlyUsedEntry_AndTryGetPromotesToMru()
    {
        var cache = new TranslationLruCache(capacity: 2);
        cache.Set(DetectedLanguage.En, "First", "첫 번째");
        cache.Set(DetectedLanguage.En, "Second", "두 번째");

        // Promote "First" to MRU so "Second" becomes LRU
        Assert.True(cache.TryGet(DetectedLanguage.En, "first!", out var promoted));
        Assert.Equal("첫 번째", promoted);

        // Insert "Third" -> should evict "Second" (LRU), NOT "First"
        cache.Set(DetectedLanguage.En, "Third", "세 번째");

        Assert.Equal(2, cache.Count);
        Assert.True(cache.TryGet(DetectedLanguage.En, "First", out _));
        Assert.True(cache.TryGet(DetectedLanguage.En, "Third", out _));
        Assert.False(cache.TryGet(DetectedLanguage.En, "Second", out _));
    }

    [Fact]
    public void Set_IgnoresWhitespaceOrPunctuationOnlyInputs_AndClearEmptiesEntries()
    {
        var cache = new TranslationLruCache(capacity: 8);
        cache.Set(DetectedLanguage.En, "   ", "ignored");
        cache.Set(DetectedLanguage.En, "...?!", "ignored");
        cache.Set(DetectedLanguage.En, "Valid", "   ");

        Assert.Equal(0, cache.Count);

        cache.Set(DetectedLanguage.En, "Valid", "유효함");
        Assert.Equal(1, cache.Count);

        cache.Clear();
        Assert.Equal(0, cache.Count);
        Assert.False(cache.TryGet(DetectedLanguage.En, "Valid", out _));
    }

    [Fact]
    public void TargetLanguage_IsolatesEntries_AndInvalidCapacityThrows()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TranslationLruCache(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TranslationLruCache(-5));

        var cache = new TranslationLruCache(4);
        cache.Set(DetectedLanguage.En, "Hello", "안녕하세요", targetLanguage: "ko");
        cache.Set(DetectedLanguage.En, "Hello", "こんにちは", targetLanguage: "ja");

        Assert.True(cache.TryGet(DetectedLanguage.En, "hello!", out var ko, targetLanguage: "ko"));
        Assert.True(cache.TryGet(DetectedLanguage.En, "hello!", out var ja, targetLanguage: "ja"));
        Assert.Equal("안녕하세요", ko);
        Assert.Equal("こんにちは", ja);
    }

    [Fact]
    public async Task ConcurrentReadsAndWrites_RemainThreadSafeWithinCapacity()
    {
        var cache = new TranslationLruCache(capacity: 32);
        var tasks = Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
        {
            for (var i = 0; i < 200; i++)
            {
                var key = $"Line {(worker * 17 + i) % 64}!";
                cache.Set(DetectedLanguage.En, key, $"번역 {i}");
                cache.TryGet(DetectedLanguage.En, key, out _);
            }
        }));

        await Task.WhenAll(tasks);

        Assert.InRange(cache.Count, 1, 32);
        Assert.True(cache.Hits > 0);
    }
}
