using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Core.Inference;

namespace GalaxyLiveSubtitle.Core.Ui;

public enum SubtitleDisplayMode
{
    Bilingual = 0,
    TranslatedOnly = 1,
    OriginalOnly = 2
}

public enum SubtitleThemePreset
{
    CinemaScrim = 0,
    SoftTranslucent = 1,
    CleanOutline = 2,
    HighContrastYellow = 3
}

public enum OverlayPositionPreset
{
    ShortFormSafe = 0,
    StandardBottom = 1,
    TopSafe = 2,
    Custom = 3
}

public enum BilingualLineOrder
{
    KoreanTop = 0,
    OriginalTop = 1
}

public sealed record SubtitleRuntimePreferences(
    AudioSourceMode AudioSource = AudioSourceMode.InternalMedia,
    SpokenLanguageHint LanguageHint = SpokenLanguageHint.Auto,
    PerformancePreset Preset = PerformancePreset.Balanced,
    bool ShowSoundEventLabels = true,
    bool MaskProfanity = false,
    string GlossaryText = "",
    bool AutoFallbackToMicrophone = true,
    bool MicrophoneSpeakerBoost = true)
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

    public int LandscapeOffsetX { get; init; }

    public int LandscapeOffsetY { get; init; }

    public bool HasCustomLandscapePosition { get; init; }

    public bool IsDragEditMode { get; init; }

    public SubtitleDisplayMode DisplayMode { get; init; } = SubtitleDisplayMode.Bilingual;

    public bool IsRollUpMode { get; init; }

    public bool IsMinimizedBubble { get; init; }

    public SubtitleThemePreset ThemePreset { get; init; } = SubtitleThemePreset.CinemaScrim;

    public OverlayPositionPreset PositionPreset { get; init; } = OverlayPositionPreset.ShortFormSafe;

    public BilingualLineOrder BilingualOrder { get; init; } = BilingualLineOrder.KoreanTop;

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
        bool isMinimizedBubble = false,
        SubtitleThemePreset themePreset = SubtitleThemePreset.CinemaScrim,
        OverlayPositionPreset positionPreset = OverlayPositionPreset.ShortFormSafe,
        BilingualLineOrder bilingualOrder = BilingualLineOrder.KoreanTop,
        int landscapeOffsetX = 0,
        int landscapeOffsetY = 0,
        bool hasCustomLandscapePosition = false)
    {
        FontSizeSp = fontSizeSp;
        BackgroundAlphaPercent = backgroundAlphaPercent;
        OffsetX = offsetX;
        OffsetY = offsetY;
        LandscapeOffsetX = landscapeOffsetX;
        LandscapeOffsetY = landscapeOffsetY;
        HasCustomLandscapePosition = hasCustomLandscapePosition;
        IsDragEditMode = isDragEditMode;
        DisplayMode = displayMode;
        IsRollUpMode = isRollUpMode;
        IsMinimizedBubble = isMinimizedBubble;
        ThemePreset = themePreset;
        PositionPreset = positionPreset;
        BilingualOrder = bilingualOrder;
    }

    public byte GetBackgroundAlphaByte()
    {
        var scaled = (int)Math.Round(BackgroundAlphaPercent * 255.0 / 100.0, MidpointRounding.AwayFromZero);
        return (byte)Math.Clamp(scaled, 0, 255);
    }
}
