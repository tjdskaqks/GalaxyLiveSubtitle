namespace GalaxyLiveSubtitle.Core.Ui;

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

    public OverlayStyleSettings()
    {
    }

    public OverlayStyleSettings(
        float fontSizeSp,
        int backgroundAlphaPercent = DefaultBackgroundAlphaPercent,
        int offsetX = 0,
        int offsetY = 0,
        bool isDragEditMode = false)
    {
        FontSizeSp = fontSizeSp;
        BackgroundAlphaPercent = backgroundAlphaPercent;
        OffsetX = offsetX;
        OffsetY = offsetY;
        IsDragEditMode = isDragEditMode;
    }

    public byte GetBackgroundAlphaByte()
    {
        var scaled = (int)Math.Round(BackgroundAlphaPercent * 255.0 / 100.0, MidpointRounding.AwayFromZero);
        return (byte)Math.Clamp(scaled, 0, 255);
    }
}
