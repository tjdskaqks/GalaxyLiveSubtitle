using GalaxyLiveSubtitle.Core.Inference;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Inference;

public sealed class SubtitleGlossaryAndFilterTests
{
    [Fact]
    public void Glossary_Parse_HandlesCommentsBlanksDuplicatesAndLongestFirst()
    {
        const string raw = """
            # comment line
            // another comment

            AI = 인공지능
            OpenAI = 오픈AI
            ai = AI(인공지능)
            invalid_line_without_equals
            =missing_key
            missing_value=
            Galaxy S25 = 갤럭시 S25
            """;

        var glossary = SubtitleGlossary.Parse(raw);

        Assert.False(glossary.IsEmpty);
        Assert.Equal(3, glossary.Entries.Count);
        // Longest source term first so "Galaxy S25" and "OpenAI" apply before "AI"
        Assert.Equal("Galaxy S25", glossary.Entries[0].SourceTerm);
        Assert.Equal("OpenAI", glossary.Entries[1].SourceTerm);
        Assert.Equal("ai", glossary.Entries[2].SourceTerm);
        Assert.Equal("AI(인공지능)", glossary.Entries[2].TargetTerm);
    }

    [Fact]
    public void Glossary_Apply_ReplacesCaseInsensitivelyWithoutClobberingSubstrings()
    {
        var glossary = SubtitleGlossary.Parse("cat=고양이\nOpenAI=오픈AI\nLLM=거대언어모델");

        var replaced = glossary.Apply("The Cat category uses openai and llm.");

        Assert.Equal("The 고양이 category uses 오픈AI and 거대언어모델.", replaced);
    }

    [Fact]
    public void Glossary_FormatPromptHint_ProducesCompactHintOrEmpty()
    {
        Assert.Equal(string.Empty, SubtitleGlossary.Empty.FormatPromptHint());

        var glossary = SubtitleGlossary.Parse("Kubernetes=쿠버네티스\nPod=파드");
        var hint = glossary.FormatPromptHint();

        Assert.Contains("Kubernetes => 쿠버네티스", hint);
        Assert.Contains("Pod => 파드", hint);
    }

    [Theory]
    [InlineData("<|en|><|NEUTRAL|><|Music|>", "[음악]")]
    [InlineData("<|ko|><|BGM|>", "[음악]")]
    [InlineData("<|en|><|HAPPY|><|Laughter|>", "[웃음]")]
    [InlineData("<|ja|><|Applause|>", "[박수]")]
    [InlineData("<|en|><|Music|><|Applause|>", "[음악] [박수]")]
    public void TextFilter_SoundEventOnly_ReturnsKoreanSoundLabel_WhenEnabled(string rawText, string expectedLabel)
    {
        var result = SubtitleTextFilter.FilterSttOutput(
            rawText,
            cleanText: string.Empty,
            new SubtitleFilterOptions(ShowSoundEventLabels: true));

        Assert.False(result.IsSuppressed);
        Assert.True(result.IsSoundEventOnly);
        Assert.Equal(expectedLabel, result.Text);
    }

    [Fact]
    public void TextFilter_SoundEventOnly_IsSuppressed_WhenShowSoundEventLabelsIsFalse()
    {
        var result = SubtitleTextFilter.FilterSttOutput(
            "<|en|><|Music|><|Laughter|>",
            cleanText: string.Empty,
            new SubtitleFilterOptions(ShowSoundEventLabels: false));

        Assert.True(result.IsSuppressed);
        Assert.True(result.IsSoundEventOnly);
        Assert.Equal(string.Empty, result.Text);
    }

    [Theory]
    [InlineData("Thank you for watching.")]
    [InlineData("Thanks for watching!")]
    [InlineData("Please subscribe")]
    [InlineData("자막 제공")]
    [InlineData("MBC 뉴스")]
    [InlineData("시청해 주셔서 감사합니다.")]
    public void TextFilter_SuppressesKnownHallucinations(string hallucination)
    {
        var suppressed = SubtitleTextFilter.FilterSttOutput(
            hallucination,
            hallucination,
            new SubtitleFilterOptions(SuppressHallucinations: true));

        Assert.True(suppressed.IsSuppressed);
        Assert.False(suppressed.IsSoundEventOnly);

        var allowed = SubtitleTextFilter.FilterSttOutput(
            hallucination,
            hallucination,
            new SubtitleFilterOptions(SuppressHallucinations: false));

        Assert.False(allowed.IsSuppressed);
        Assert.Equal(hallucination, allowed.Text);
    }

    [Theory]
    [InlineData("아아아아아아아")]
    [InlineData("ha ha ha ha ha ha")]
    [InlineData("la la la la la")]
    [InlineData("하하하하하하하하")]
    public void TextFilter_SuppressesExcessiveRepetition(string repetitive)
    {
        var result = SubtitleTextFilter.FilterSttOutput(
            repetitive,
            repetitive,
            new SubtitleFilterOptions(SuppressHallucinations: true));

        Assert.True(result.IsSuppressed);
    }

    [Fact]
    public void TextFilter_NormalDialogue_PassesThroughUnchanged()
    {
        var result = SubtitleTextFilter.FilterSttOutput(
            "<|en|><|Speech|>We need to ship this feature today.",
            "We need to ship this feature today.",
            new SubtitleFilterOptions());

        Assert.False(result.IsSuppressed);
        Assert.False(result.IsSoundEventOnly);
        Assert.Equal("We need to ship this feature today.", result.Text);
    }

    [Fact]
    public void TextFilter_MaskProfanity_MasksEnglishAndKoreanMiddleChars_OnlyWhenEnabled()
    {
        const string english = "What the fuck is this shit in class?";
        const string korean = "진짜 씨발 개새끼 같네";

        var maskedEn = SubtitleTextFilter.FilterSttOutput(
            english,
            english,
            new SubtitleFilterOptions(MaskProfanity: true));
        Assert.Equal("What the f**k is this s**t in class?", maskedEn.Text);

        var maskedKo = SubtitleTextFilter.FilterTranslatedOutput(
            korean,
            new SubtitleFilterOptions(MaskProfanity: true));
        Assert.Equal("진짜 씨* 개*끼 같네", maskedKo.Text);

        var unmasked = SubtitleTextFilter.FilterSttOutput(
            english,
            english,
            new SubtitleFilterOptions(MaskProfanity: false));
        Assert.Equal(english, unmasked.Text);
    }
}
