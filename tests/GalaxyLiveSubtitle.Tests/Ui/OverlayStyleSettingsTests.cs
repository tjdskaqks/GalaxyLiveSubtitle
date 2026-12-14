using GalaxyLiveSubtitle.Core.Ui;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Ui;

public sealed class OverlayStyleSettingsTests
{
    [Fact]
    public void Defaults_MatchExpectedOverlayStyleSpec()
    {
        var settings = new OverlayStyleSettings();

        Assert.Equal(20f, settings.FontSizeSp);
        Assert.Equal(20f * 0.72f, settings.PreviewFontSizeSp, precision: 3);
        Assert.Equal(72, settings.BackgroundAlphaPercent);
        Assert.Equal((byte)184, settings.GetBackgroundAlphaByte());
        Assert.Equal(0, settings.OffsetX);
        Assert.Equal(0, settings.OffsetY);
        Assert.False(settings.IsDragEditMode);
    }

    [Theory]
    [InlineData(5f, 14f)]
    [InlineData(14f, 14f)]
    [InlineData(24.5f, 24.5f)]
    [InlineData(32f, 32f)]
    [InlineData(60f, 32f)]
    public void FontSizeSp_IsClampedBetween14And32(float input, float expected)
    {
        var settings = new OverlayStyleSettings(fontSizeSp: input);

        Assert.Equal(expected, settings.FontSizeSp);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void FontSizeSp_NonFiniteValues_FallbackToDefault(float input)
    {
        var settings = new OverlayStyleSettings(fontSizeSp: input);

        Assert.Equal(OverlayStyleSettings.DefaultFontSizeSp, settings.FontSizeSp);
    }

    [Theory]
    [InlineData(14f, 11f)]
    [InlineData(15f, 11f)]
    [InlineData(20f, 14.4f)]
    [InlineData(32f, 23.04f)]
    public void PreviewFontSizeSp_EnforcesMinimumOf11Sp(float fontSizeSp, float expectedPreviewSp)
    {
        var settings = new OverlayStyleSettings(fontSizeSp: fontSizeSp);

        Assert.Equal(expectedPreviewSp, settings.PreviewFontSizeSp, precision: 2);
    }

    [Theory]
    [InlineData(-20, 0, 0)]
    [InlineData(0, 0, 0)]
    [InlineData(50, 50, 128)]
    [InlineData(72, 72, 184)]
    [InlineData(100, 100, 255)]
    [InlineData(150, 100, 255)]
    public void BackgroundAlphaPercent_IsClampedAndConvertsToArgbAlphaByte(
        int inputPercent,
        int expectedPercent,
        byte expectedAlphaByte)
    {
        var settings = new OverlayStyleSettings(fontSizeSp: 20f, backgroundAlphaPercent: inputPercent);

        Assert.Equal(expectedPercent, settings.BackgroundAlphaPercent);
        Assert.Equal(expectedAlphaByte, settings.GetBackgroundAlphaByte());
    }

    [Fact]
    public void WithExpression_PreservesClampingAndUpdatesOffsetsAndDragMode()
    {
        var initial = new OverlayStyleSettings();
        var updated = initial with
        {
            FontSizeSp = 99f,
            BackgroundAlphaPercent = -10,
            OffsetX = 48,
            OffsetY = 160,
            IsDragEditMode = true
        };

        Assert.Equal(32f, updated.FontSizeSp);
        Assert.Equal(0, updated.BackgroundAlphaPercent);
        Assert.Equal((byte)0, updated.GetBackgroundAlphaByte());
        Assert.Equal(48, updated.OffsetX);
        Assert.Equal(160, updated.OffsetY);
        Assert.True(updated.IsDragEditMode);
    }

    [Fact]
    public void S3OverlayExtensions_DefaultValuesAndWithUpdates_Work()
    {
        var defaults = new OverlayStyleSettings();
        Assert.Equal(SubtitleDisplayMode.Bilingual, defaults.DisplayMode);
        Assert.False(defaults.IsRollUpMode);
        Assert.False(defaults.IsMinimizedBubble);

        var updated = defaults with
        {
            DisplayMode = SubtitleDisplayMode.TranslatedOnly,
            IsRollUpMode = true,
            IsMinimizedBubble = true
        };

        Assert.Equal(SubtitleDisplayMode.TranslatedOnly, updated.DisplayMode);
        Assert.True(updated.IsRollUpMode);
        Assert.True(updated.IsMinimizedBubble);
    }

    [Fact]
    public void LandscapeOffsets_DefaultToZeroAndPreservePortraitCoordinatesIndependently()
    {
        var defaults = new OverlayStyleSettings();
        Assert.Equal(0, defaults.LandscapeOffsetX);
        Assert.Equal(0, defaults.LandscapeOffsetY);
        Assert.False(defaults.HasCustomLandscapePosition);

        var dragged = defaults with
        {
            PositionPreset = OverlayPositionPreset.Custom,
            OffsetX = -40,
            OffsetY = 560,
            LandscapeOffsetX = 120,
            LandscapeOffsetY = 84,
            HasCustomLandscapePosition = true
        };

        Assert.Equal(OverlayPositionPreset.Custom, dragged.PositionPreset);
        Assert.Equal(-40, dragged.OffsetX);
        Assert.Equal(560, dragged.OffsetY);
        Assert.Equal(120, dragged.LandscapeOffsetX);
        Assert.Equal(84, dragged.LandscapeOffsetY);
        Assert.True(dragged.HasCustomLandscapePosition);
    }

    [Fact]
    public void RuntimePreferences_DefaultsMatchExpectedProfile()
    {
        var prefs = SubtitleRuntimePreferences.Default;

        Assert.Equal(Core.Audio.AudioSourceMode.InternalMedia, prefs.AudioSource);
        Assert.Equal(Core.Inference.SpokenLanguageHint.Auto, prefs.LanguageHint);
        Assert.Equal(Core.Inference.PerformancePreset.Balanced, prefs.Preset);
        Assert.True(prefs.ShowSoundEventLabels);
        Assert.False(prefs.MaskProfanity);
        Assert.Equal(string.Empty, prefs.GlossaryText);
        Assert.True(prefs.AutoFallbackToMicrophone);
    }
}
