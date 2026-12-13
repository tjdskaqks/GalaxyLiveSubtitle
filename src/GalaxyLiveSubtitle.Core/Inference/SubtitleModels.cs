namespace GalaxyLiveSubtitle.Core.Inference;

public enum SubtitleStage
{
    Cleared = 0,
    PreviewOriginal,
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
    string? DefaultPromptTemplate = null)
{
    public static readonly TimeSpan DefaultFadeOutDuration = TimeSpan.FromMilliseconds(3_500);
}
