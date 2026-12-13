using GalaxyLiveSubtitle.Core.Inference;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Inference;

public sealed class SlidingWindowTranslationContextTests
{
    private const string Template =
        "Translate {source_lang} to Korean.\n{context_block}Line: {source_text}";

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(3)]
    public void Constructor_OutOfRangeMaxSentences_ThrowsArgumentOutOfRangeException(int invalidMax)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SlidingWindowTranslationContext(invalidMax));
    }

    [Fact]
    public void Add_EnforcesStrictMaxWindowEviction_KeepingOnlyLatestEntries()
    {
        var context = new SlidingWindowTranslationContext(maxSentences: 2);

        context.Add("Line 1", "1번 자막");
        context.Add("Line 2", "2번 자막");
        context.Add("Line 3", "3번 자막");
        context.Add("Line 4", "4번 자막");

        Assert.Equal(2, context.Count);
        var entries = context.Entries;
        Assert.Equal("Line 3", entries[0].SourceText);
        Assert.Equal("3번 자막", entries[0].TranslatedKorean);
        Assert.Equal("Line 4", entries[1].SourceText);
        Assert.Equal("4번 자막", entries[1].TranslatedKorean);
    }

    [Theory]
    [InlineData(DetectedLanguage.En, "English")]
    [InlineData(DetectedLanguage.Ja, "Japanese")]
    [InlineData(DetectedLanguage.Zh, "Chinese")]
    [InlineData(DetectedLanguage.Yue, "Cantonese")]
    public void BuildPrompt_EmptyContext_ReplacesLanguageAndSourceText_WithEmptyContextBlock(
        DetectedLanguage language,
        string expectedLanguageName)
    {
        var context = new SlidingWindowTranslationContext(maxSentences: 2);

        var prompt = context.BuildPrompt(Template, language, "Hello world");

        Assert.Equal($"Translate {expectedLanguageName} to Korean.\nLine: Hello world", prompt);
    }

    [Fact]
    public void BuildPrompt_WithHistory_InjectsRecentEntriesAndClearsOnSeek()
    {
        var context = new SlidingWindowTranslationContext(maxSentences: 2);
        context.Add("Who is there?", "거기 누구세요?");
        context.Add("It is me, Sarah.", "저예요, 사라.");

        var withContext = context.BuildPrompt(Template, DetectedLanguage.En, "Open the door!");
        Assert.Contains("English", withContext);
        Assert.Contains("Who is there?", withContext);
        Assert.Contains("거기 누구세요?", withContext);
        Assert.Contains("It is me, Sarah.", withContext);
        Assert.Contains("저예요, 사라.", withContext);
        Assert.Contains("Line: Open the door!", withContext);

        // Simulate Seek -> Clear()
        context.Clear();
        Assert.Equal(0, context.Count);

        var afterClear = context.BuildPrompt(Template, DetectedLanguage.En, "New scene line.");
        Assert.DoesNotContain("Sarah", afterClear);
        Assert.DoesNotContain("사라", afterClear);
        Assert.Equal("Translate English to Korean.\nLine: New scene line.", afterClear);
    }

    [Fact]
    public void Add_WhitespaceValues_AreIgnoredWithoutEvictingValidHistory()
    {
        var context = new SlidingWindowTranslationContext(maxSentences: 1);
        context.Add("Valid line", "유효한 자막");

        context.Add("   ", "빈 원문");
        context.Add("Valid 2", "   ");

        Assert.Equal(1, context.Count);
        Assert.Equal("Valid line", context.Entries[0].SourceText);
    }
}
