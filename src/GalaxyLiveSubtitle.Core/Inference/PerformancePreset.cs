namespace GalaxyLiveSubtitle.Core.Inference;

public enum SpokenLanguageHint
{
    Auto = 0,
    En,
    Ja,
    Zh,
    Ko
}

public enum PerformancePreset
{
    UltraFast = 0,
    Balanced = 1,
    HighQuality = 2
}

public sealed record PerformancePresetProfile(
    PerformancePreset Preset,
    int SilenceFlushMs,
    int MaxUtteranceMs,
    int MaxContextSentences,
    int MaxTokens)
{
    public static PerformancePresetProfile Resolve(PerformancePreset preset) => preset switch
    {
        PerformancePreset.UltraFast => new PerformancePresetProfile(
            PerformancePreset.UltraFast,
            SilenceFlushMs: 260,
            MaxUtteranceMs: 3_500,
            MaxContextSentences: 0,
            MaxTokens: 64),
        PerformancePreset.Balanced => new PerformancePresetProfile(
            PerformancePreset.Balanced,
            SilenceFlushMs: 350,
            MaxUtteranceMs: 4_500,
            MaxContextSentences: 1,
            MaxTokens: 96),
        PerformancePreset.HighQuality => new PerformancePresetProfile(
            PerformancePreset.HighQuality,
            SilenceFlushMs: 550,
            MaxUtteranceMs: 5_500,
            MaxContextSentences: 2,
            MaxTokens: 144),
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unsupported performance preset.")
    };

    public VadChunkingOptions ToVadChunkingOptions(int sampleRateHz = 16_000, int minUtteranceMs = 180)
        => new(sampleRateHz, SilenceFlushMs, MaxUtteranceMs, minUtteranceMs, PreRollMs: 320, SplitOverlapMs: 250);
}
