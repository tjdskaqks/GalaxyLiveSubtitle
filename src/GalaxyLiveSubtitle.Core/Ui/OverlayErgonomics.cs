namespace GalaxyLiveSubtitle.Core.Ui;

public sealed record SubtitleThemeColors(
    uint PrimaryTextArgb,
    uint SecondaryTextArgb,
    uint BackgroundArgb,
    uint OutlineStrokeArgb,
    float OutlineWidthDp,
    bool UsesOutline,
    int EffectiveAlphaPercent);

public static class SubtitleThemePalette
{
    public static SubtitleThemeColors Resolve(SubtitleThemePreset preset, int backgroundAlphaPercent)
    {
        var clampedPercent = Math.Clamp(backgroundAlphaPercent, 0, 100);
        return preset switch
        {
            SubtitleThemePreset.SoftTranslucent => BuildScrimTheme(
                primaryTextArgb: 0xFFFFFFFFu,
                secondaryTextArgb: 0xFFE2E8F0u,
                alphaPercent: Math.Max(60, Math.Min(clampedPercent, 72))),

            SubtitleThemePreset.CleanOutline => new SubtitleThemeColors(
                PrimaryTextArgb: 0xFFFFFFFFu,
                SecondaryTextArgb: 0xFFF1F5F9u,
                BackgroundArgb: 0x00000000u,
                OutlineStrokeArgb: 0xFF000000u,
                OutlineWidthDp: 2.0f,
                UsesOutline: true,
                EffectiveAlphaPercent: 0),

            SubtitleThemePreset.HighContrastYellow => BuildScrimTheme(
                primaryTextArgb: 0xFFFFFF00u,
                secondaryTextArgb: 0xFFFFFFFFu,
                alphaPercent: Math.Max(95, clampedPercent)),

            _ => BuildScrimTheme(
                primaryTextArgb: 0xFFFFFFFFu,
                secondaryTextArgb: 0xFFD8DEE9u,
                alphaPercent: Math.Max(68, clampedPercent))
        };
    }

    private static SubtitleThemeColors BuildScrimTheme(uint primaryTextArgb, uint secondaryTextArgb, int alphaPercent)
    {
        var alphaByte = (byte)Math.Clamp((int)Math.Round(alphaPercent * 255.0 / 100.0, MidpointRounding.AwayFromZero), 0, 255);
        var bgArgb = ((uint)alphaByte << 24) | 0x00000000u;
        return new SubtitleThemeColors(
            PrimaryTextArgb: primaryTextArgb,
            SecondaryTextArgb: secondaryTextArgb,
            BackgroundArgb: bgArgb,
            OutlineStrokeArgb: 0xE6000000u,
            OutlineWidthDp: 0f,
            UsesOutline: false,
            EffectiveAlphaPercent: alphaPercent);
    }
}

/// <summary>
/// WCAG 2.2 relative luminance & contrast ratio calculator verifying subtitle legibility
/// over worst-case pure white (#FFFFFF) video backgrounds.
/// </summary>
public static class WcagContrastCalculator
{
    public static double ContrastRatioOverWhiteScrim(uint foregroundArgb, uint scrimArgb, byte scrimAlpha)
    {
        var alpha = scrimAlpha / 255.0;
        var sr = ((scrimArgb >> 16) & 0xFF) / 255.0;
        var sg = ((scrimArgb >> 8) & 0xFF) / 255.0;
        var sb = (scrimArgb & 0xFF) / 255.0;

        // Alpha composite scrim over worst-case white (#FFFFFF) video frame
        var bgR = (sr * alpha) + (1.0 - alpha);
        var bgG = (sg * alpha) + (1.0 - alpha);
        var bgB = (sb * alpha) + (1.0 - alpha);

        var fgR = ((foregroundArgb >> 16) & 0xFF) / 255.0;
        var fgG = ((foregroundArgb >> 8) & 0xFF) / 255.0;
        var fgB = (foregroundArgb & 0xFF) / 255.0;

        var lumBg = RelativeLuminance(bgR, bgG, bgB);
        var lumFg = RelativeLuminance(fgR, fgG, fgB);

        var lighter = Math.Max(lumFg, lumBg);
        var darker = Math.Min(lumFg, lumBg);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(double r, double g, double b)
        => (0.2126 * Linearize(r)) + (0.7152 * Linearize(g)) + (0.0722 * Linearize(b));

    private static double Linearize(double channel)
        => channel <= 0.03928 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
}

public sealed record OverlaySafeZoneLayout(
    bool AnchorTop,
    int OffsetX,
    int OffsetY,
    int MarginLeftPx,
    int MarginRightPx,
    int MaxTextWidthPx,
    int MinDragYPx,
    int MaxDragYPx);

/// <summary>
/// Computes eye-ergonomic safe-zone coordinates for 9:16 short-form video (Instagram Reels / YouTube Shorts / TikTok)
/// and 16:9 landscape playback based on Kurzhals et al. (CHI '17), BBC Subtitle Guidelines v1.2.5,
/// and 2026 organic vertical player chrome measurements.
/// </summary>
public static class OverlaySafeZoneCalculator
{
    public static OverlaySafeZoneLayout CalculateLayout(
        int screenWidthPx,
        int screenHeightPx,
        int statusBarPx,
        int navBarPx,
        OverlayPositionPreset preset,
        int customOffsetX,
        int customOffsetY)
        => CalculateLayout(
            screenWidthPx,
            screenHeightPx,
            statusBarPx,
            navBarPx,
            preset,
            customOffsetX,
            customOffsetY,
            customLandscapeOffsetX: customOffsetX,
            customLandscapeOffsetY: customOffsetY,
            hasCustomLandscapePosition: true);

    public static OverlaySafeZoneLayout CalculateLayout(
        int screenWidthPx,
        int screenHeightPx,
        int statusBarPx,
        int navBarPx,
        OverlayPositionPreset preset,
        int customOffsetX,
        int customOffsetY,
        int customLandscapeOffsetX,
        int customLandscapeOffsetY,
        bool hasCustomLandscapePosition)
    {
        var width = Math.Max(320, screenWidthPx);
        var height = Math.Max(320, screenHeightPx);
        var safeTop = Math.Max(0, statusBarPx);
        var safeBottom = Math.Max(0, navBarPx);
        var isPortrait = height > width;

        var minDragY = safeBottom;
        var maxDragY = Math.Max(minDragY, height - safeTop - (isPortrait ? 120 : 100));

        if (preset == OverlayPositionPreset.TopSafe)
        {
            var marginSide = (int)Math.Round(width * (isPortrait ? 0.06 : 0.12));
            var topOffset = Math.Max(safeTop + 16, (int)Math.Round(height * (isPortrait ? 0.12 : 0.08)));
            return new OverlaySafeZoneLayout(
                AnchorTop: true,
                OffsetX: 0,
                OffsetY: topOffset,
                MarginLeftPx: marginSide,
                MarginRightPx: marginSide,
                MaxTextWidthPx: Math.Max(200, width - (marginSide * 2)),
                MinDragYPx: safeTop,
                MaxDragYPx: maxDragY);
        }

        if (preset == OverlayPositionPreset.ShortFormSafe && isPortrait)
        {
            // Avoid 16-25% bottom captions/chrome and 13-17% right action button rail while staying near face focal area.
            var marginLeft = (int)Math.Round(width * 0.055);
            var marginRight = (int)Math.Round(width * 0.165);
            var offsetY = Math.Max(safeBottom + 24, (int)Math.Round(height * 0.24));
            var offsetX = (marginLeft - marginRight) / 2;
            return new OverlaySafeZoneLayout(
                AnchorTop: false,
                OffsetX: offsetX,
                OffsetY: Math.Clamp(offsetY, minDragY, maxDragY),
                MarginLeftPx: marginLeft,
                MarginRightPx: marginRight,
                MaxTextWidthPx: Math.Max(200, width - marginLeft - marginRight),
                MinDragYPx: minDragY,
                MaxDragYPx: maxDragY);
        }

        if (preset == OverlayPositionPreset.Custom)
        {
            if (isPortrait)
            {
                var marginSide = (int)Math.Round(width * 0.055);
                var maxHorizontalShift = Math.Max(0, (width / 2) - 48);
                return new OverlaySafeZoneLayout(
                    AnchorTop: false,
                    OffsetX: Math.Clamp(customOffsetX, -maxHorizontalShift, maxHorizontalShift),
                    OffsetY: Math.Clamp(customOffsetY, minDragY, maxDragY),
                    MarginLeftPx: marginSide,
                    MarginRightPx: marginSide,
                    MaxTextWidthPx: Math.Max(200, width - (marginSide * 2)),
                    MinDragYPx: minDragY,
                    MaxDragYPx: maxDragY);
            }

            if (hasCustomLandscapePosition)
            {
                var marginSide = (int)Math.Round(width * 0.12);
                var maxHorizontalShift = Math.Max(0, (width / 2) - 48);
                return new OverlaySafeZoneLayout(
                    AnchorTop: false,
                    OffsetX: Math.Clamp(customLandscapeOffsetX, -maxHorizontalShift, maxHorizontalShift),
                    OffsetY: Math.Clamp(customLandscapeOffsetY, minDragY, maxDragY),
                    MarginLeftPx: marginSide,
                    MarginRightPx: marginSide,
                    MaxTextWidthPx: Math.Max(200, width - (marginSide * 2)),
                    MinDragYPx: minDragY,
                    MaxDragYPx: maxDragY);
            }

            // Landscape without a dedicated landscape custom drag falls back cleanly to BBC 16:9 bottom safe zone
            // so a tall portrait custom Y offset never lands across the middle of a landscape video.
        }

        // StandardBottom (and landscape ShortFormSafe / uncustomized landscape): symmetric BBC width margins & compact 9% bottom offset.
        var standardSide = (int)Math.Round(width * (isPortrait ? 0.06 : 0.12));
        var standardBottomY = Math.Max(safeBottom + 16, (int)Math.Round(height * 0.09));
        return new OverlaySafeZoneLayout(
            AnchorTop: false,
            OffsetX: 0,
            OffsetY: Math.Clamp(standardBottomY, minDragY, maxDragY),
            MarginLeftPx: standardSide,
            MarginRightPx: standardSide,
            MaxTextWidthPx: Math.Max(200, width - (standardSide * 2)),
            MinDragYPx: minDragY,
            MaxDragYPx: maxDragY);
    }

    public static (int ClampedX, int ClampedY) ClampDragPosition(
        int nextX,
        int nextY,
        int screenWidthPx,
        int viewWidthPx,
        OverlaySafeZoneLayout safeZone)
    {
        ArgumentNullException.ThrowIfNull(safeZone);

        var width = Math.Max(320, screenWidthPx);
        var effectiveHalfView = Math.Clamp(viewWidthPx / 2, 36, Math.Max(36, (width / 2) - 16));
        var maxHorizontalShift = Math.Max(0, (width / 2) - effectiveHalfView);
        var clampedX = Math.Clamp(nextX, -maxHorizontalShift, maxHorizontalShift);
        var clampedY = Math.Clamp(nextY, safeZone.MinDragYPx, safeZone.MaxDragYPx);
        return (clampedX, clampedY);
    }
}
