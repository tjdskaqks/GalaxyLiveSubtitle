using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Core.Inference;

namespace GalaxyLiveSubtitle.Core.Ui;

public enum SubtitleDisplayMode
{
    Bilingual = 0,
    TranslatedOnly = 1,
    OriginalOnly = 2
}

public sealed record SubtitleRuntimePreferences(
    AudioSourceMode AudioSource = AudioSourceMode.InternalMedia,
    SpokenLanguageHint LanguageHint = SpokenLanguageHint.Auto,
    PerformancePreset Preset = PerformancePreset.Balanced,
    bool ShowSoundEventLabels = true,
    bool MaskProfanity = false,
    string GlossaryText = "")
{
    public static SubtitleRuntimePreferences Default { get; } = new();

    public SubtitleFilterOptions ToFilterOptions()
        => new(
            SuppressHallucinations: true,
            ShowSoundEventLabels: ShowSoundEventLabels,
            MaskProfanity: MaskProfanity);
}

public sealed record OverlayStyleSettings
{
    public const float MinFontSizeSp = 14f;
    public const float MaxFontSizeSp = 32f;
    public const float DefaultFontSizeSp = 20f;
    public const float MinPreviewFontSizeSp = 11f;
    public const float PreviewFontScale = 0.72f;

    public const int MinBackgroundAlphaPercent = 0;
    public const int MaxBackgroundAlphaPercent = 100;
    public const int DefaultBackgroundAlphaPercent = 72;

    public static OverlayStyleSettings Default { get; } = new();

    public float FontSizeSp
    {
        get;
        init => field = float.IsFinite(value)
            ? Math.Clamp(value, MinFontSizeSp, MaxFontSizeSp)
            : DefaultFontSizeSp;
    } = DefaultFontSizeSp;

    public float PreviewFontSizeSp => Math.Max(MinPreviewFontSizeSp, FontSizeSp * PreviewFontScale);

    public int BackgroundAlphaPercent
    {
        get;
        init => field = Math.Clamp(value, MinBackgroundAlphaPercent, MaxBackgroundAlphaPercent);
    } = DefaultBackgroundAlphaPercent;

    public int OffsetX { get; init; }

    public int OffsetY { get; init; }

    public bool IsDragEditMode { get; init; }

    public SubtitleDisplayMode DisplayMode { get; init; } = SubtitleDisplayMode.Bilingual;

    public bool IsRollUpMode { get; init; }

    public bool IsMinimizedBubble { get; init; }

    public OverlayStyleSettings()
    {
    }

    public OverlayStyleSettings(
        float fontSizeSp,
        int backgroundAlphaPercent = DefaultBackgroundAlphaPercent,
        int offsetX = 0,
        int offsetY = 0,
        bool isDragEditMode = false,
        SubtitleDisplayMode displayMode = SubtitleDisplayMode.Bilingual,
        bool isRollUpMode = false,
        bool isMinimizedBubble = false)
    {
        FontSizeSp = fontSizeSp;
        BackgroundAlphaPercent = backgroundAlphaPercent;
        OffsetX = offsetX;
        OffsetY = offsetY;
        IsDragEditMode = isDragEditMode;
        DisplayMode = displayMode;
        IsRollUpMode = isRollUpMode;
        IsMinimizedBubble = isMinimizedBubble;
    }

    public byte GetBackgroundAlphaByte()
    {
        var scaled = (int)Math.Round(BackgroundAlphaPercent * 255.0 / 100.0, MidpointRounding.AwayFromZero);
        return (byte)Math.Clamp(scaled, 0, 255);
    }
}
