namespace GalaxyLiveSubtitle.Core.Inference;

public enum SubtitleStage
{
    Cleared = 0,
    PreviewOriginal,
    StreamingTranslation,
    FinalKorean,
    Translated,
    FadedOut
}

public sealed record SubtitleState(
    long UtteranceId,
    SubtitleStage Stage,
    DetectedLanguage SourceLanguage,
    string? PreviewSourceText,
    string? PrimaryKoreanText,
    bool IsTranslating);

public interface ISubtitleDisplaySink
{
    void OnSubtitleChanged(SubtitleState state);
}

public sealed record SubtitleOrchestratorOptions(
    VadChunkingOptions? VadOptions = null,
    TimeSpan? FadeOutDuration = null,
    int ContextWindowSentences = 2,
    string? DefaultPromptTemplate = null,
    int TranslationCacheCapacity = TranslationLruCache.DefaultCapacity,
    int MaxCachedPhraseLength = 48,
    TimeSpan? StreamingThrottleInterval = null,
    bool EnableCommonPhraseFastPath = true)
{
    public static readonly TimeSpan DefaultFadeOutDuration = TimeSpan.FromMilliseconds(3_500);
    public static readonly TimeSpan DefaultStreamingThrottleInterval = TimeSpan.FromMilliseconds(35);
}
