using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Inference;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Inference;

public sealed class SenseVoiceOutputParserTests
{
    [Fact]
    public void Parse_KoreanTaggedRawText_StripsControlTags_AndSkipsTranslation()
    {
        var result = new SttTranscriptionResult(
            RawText: "<|ko|><|NEUTRAL|><|Speech|><|withitn|>안녕하세요 반갑습니다.",
            DetectedLanguageTag: null);

        var parsed = SenseVoiceOutputParser.Parse(result);

        Assert.Equal(DetectedLanguage.Ko, parsed.Language);
        Assert.Equal("안녕하세요 반갑습니다.", parsed.CleanText);
        Assert.False(parsed.RequiresTranslation);
    }

    [Theory]
    [InlineData("<|en|><|HAPPY|><|Speech|><|withitn|>Hello everyone!", DetectedLanguage.En, "Hello everyone!")]
    [InlineData("<|ja|><|NEUTRAL|><|Speech|>こんにちは", DetectedLanguage.Ja, "こんにちは")]
    [InlineData("<|zh|><|Speech|>你好世界", DetectedLanguage.Zh, "你好世界")]
    [InlineData("<|yue|><|HAPPY|><|Speech|>你好嗎", DetectedLanguage.Yue, "你好嗎")]
    public void Parse_ForeignTaggedRawText_StripsTags_AndRequiresTranslation(
        string rawText,
        DetectedLanguage expectedLanguage,
        string expectedCleanText)
    {
        var result = new SttTranscriptionResult(rawText, DetectedLanguageTag: null);

        var parsed = SenseVoiceOutputParser.Parse(result);

        Assert.Equal(expectedLanguage, parsed.Language);
        Assert.Equal(expectedCleanText, parsed.CleanText);
        Assert.True(parsed.RequiresTranslation);
    }

    [Theory]
    [InlineData("en", "Good morning   everyone", DetectedLanguage.En, "Good morning everyone", true)]
    [InlineData("<|en|>", "  Check\tthis\nout  ", DetectedLanguage.En, "Check this out", true)]
    [InlineData("ko", "오늘 날씨 좋네요", DetectedLanguage.Ko, "오늘 날씨 좋네요", false)]
    [InlineData("<|KO|>", "테스트 문장입니다.", DetectedLanguage.Ko, "테스트 문장입니다.", false)]
    public void Parse_UsesDetectedLanguageTagFallback_AndNormalizesWhitespace(
        string languageTag,
        string rawText,
        DetectedLanguage expectedLanguage,
        string expectedCleanText,
        bool expectedRequiresTranslation)
    {
        var result = new SttTranscriptionResult(rawText, DetectedLanguageTag: languageTag);

        var parsed = SenseVoiceOutputParser.Parse(result);

        Assert.Equal(expectedLanguage, parsed.Language);
        Assert.Equal(expectedCleanText, parsed.CleanText);
        Assert.Equal(expectedRequiresTranslation, parsed.RequiresTranslation);
    }

    [Fact]
    public void Parse_RawTextTagTakesPrecedenceOverMetadataTag()
    {
        var result = new SttTranscriptionResult(
            RawText: "<|ko|><|NEUTRAL|><|Speech|>한국어 대사입니다",
            DetectedLanguageTag: "en");

        var parsed = SenseVoiceOutputParser.Parse(result);

        Assert.Equal(DetectedLanguage.Ko, parsed.Language);
        Assert.Equal("한국어 대사입니다", parsed.CleanText);
        Assert.False(parsed.RequiresTranslation);
    }

    [Theory]
    [InlineData("<|en|><|BGM|><|Applause|>", "en")]
    [InlineData("   \t\r\n  ", "ja")]
    [InlineData("", null)]
    public void Parse_OnlyTagsOrWhitespace_ReturnsEmptyCleanText_AndNeverRequiresTranslation(
        string rawText,
        string? languageTag)
    {
        var result = new SttTranscriptionResult(rawText, languageTag);

        var parsed = SenseVoiceOutputParser.Parse(result);

        Assert.Equal(string.Empty, parsed.CleanText);
        Assert.False(parsed.RequiresTranslation);
    }

    [Theory]
    [InlineData("Hello from an untagged stream", true)]
    [InlineData("これは日本語のテストです", true)]
    [InlineData("태그가 없어도 한국어 문장은 번역하지 않는다", false)]
    [InlineData("12345 !!! ...", false)]
    public void Parse_UnknownLanguageTag_RoutesConsistentlyUsingScriptHeuristic(
        string rawText,
        bool expectedRequiresTranslation)
    {
        var result = new SttTranscriptionResult(rawText, DetectedLanguageTag: null);

        var parsed = SenseVoiceOutputParser.Parse(result);

        Assert.Equal(DetectedLanguage.Unknown, parsed.Language);
        Assert.Equal(expectedRequiresTranslation, parsed.RequiresTranslation);
    }

    [Fact]
    public void TryExtractLanguageTagFromTokens_ExtractsFirstKnownSenseVoiceLanguageToken()
    {
        var tokens = new[] { "<|Speech|>", "<|ja|>", "<|NEUTRAL|>", "こ", "ん" };

        var tag = SenseVoiceOutputParser.TryExtractLanguageTagFromTokens(tokens);

        Assert.Equal("<|ja|>", tag);
    }
}
