using GalaxyLiveSubtitle.Core;
using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Services;
using GalaxyLiveSubtitle.Core.Ui;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Ui;

public sealed class UxErgonomicsAndOnboardingTests
{
    [Fact]
    public void EmbeddedManifest_MapsRichHumanAiMetadataForAllModels()
    {
        var manifest = ModelManifestParser.Parse(DefaultManifestResource.ReadJson());
        var byId = manifest.Models.ToDictionary(static m => m.Id, StringComparer.Ordinal);

        var whisper = byId["whisper-large-v3-turbo-int8"];
        Assert.True(whisper.IsDefault);
        Assert.False(string.IsNullOrWhiteSpace(whisper.Description));
        Assert.True(whisper.MinRamMb >= 1024);
        Assert.Contains("ko", whisper.SupportedLanguages);

        var hyMt = byId["hy-mt1.5-1.8b-q6_k"];
        Assert.True(hyMt.IsDefault);
        Assert.False(string.IsNullOrWhiteSpace(hyMt.Description));
        Assert.True(hyMt.MinRamMb >= 2048);

        var kanana = byId["kanana-2-o-1.3b-q8_0"];
        Assert.False(kanana.IsDefault);
        Assert.Contains("Kanana", kanana.Description);
        Assert.Contains("ko", kanana.SupportedLanguages);
        Assert.Contains("en", kanana.SupportedLanguages);
    }

    [Fact]
    public void SubtitleThemePalette_MeetsWcagContrastThresholdsOverPureWhiteVideo()
    {
        // CinemaScrim at default 72% alpha must achieve WCAG 2.2 AAA (>= 7.0:1) over #FFFFFF video
        var cinema = SubtitleThemePalette.Resolve(SubtitleThemePreset.CinemaScrim, OverlayStyleSettings.DefaultBackgroundAlphaPercent);
        var cinemaRatio = WcagContrastCalculator.ContrastRatioOverWhiteScrim(
            cinema.PrimaryTextArgb,
            cinema.BackgroundArgb,
            (byte)((cinema.BackgroundArgb >> 24) & 0xFF));
        Assert.True(cinemaRatio >= 7.0, $"Expected WCAG AAA >= 7.0:1 for CinemaScrim, got {cinemaRatio:F2}:1");
        Assert.False(cinema.UsesOutline);

        // SoftTranslucent at 60% alpha must achieve WCAG 2.2 AA (>= 4.5:1)
        var soft = SubtitleThemePalette.Resolve(SubtitleThemePreset.SoftTranslucent, 60);
        var softRatio = WcagContrastCalculator.ContrastRatioOverWhiteScrim(
            soft.PrimaryTextArgb,
            soft.BackgroundArgb,
            (byte)((soft.BackgroundArgb >> 24) & 0xFF));
        Assert.True(softRatio >= 4.5, $"Expected WCAG AA >= 4.5:1 for SoftTranslucent, got {softRatio:F2}:1");

        // HighContrastYellow must achieve WCAG AAA (>= 15.0:1)
        var yellow = SubtitleThemePalette.Resolve(SubtitleThemePreset.HighContrastYellow, 95);
        var yellowRatio = WcagContrastCalculator.ContrastRatioOverWhiteScrim(
            yellow.PrimaryTextArgb,
            yellow.BackgroundArgb,
            (byte)((yellow.BackgroundArgb >> 24) & 0xFF));
        Assert.True(yellowRatio >= 15.0, $"Expected HighContrastYellow >= 15.0:1, got {yellowRatio:F2}:1");

        // CleanOutline uses transparent box with explicit crisp black stroke
        var outline = SubtitleThemePalette.Resolve(SubtitleThemePreset.CleanOutline, 72);
        Assert.True(outline.UsesOutline);
        Assert.Equal((byte)0, (byte)((outline.BackgroundArgb >> 24) & 0xFF));
        Assert.True(outline.OutlineWidthDp >= 1.5f);
    }

    [Fact]
    public void OverlaySafeZoneCalculator_ShortFormPortrait_AvoidsBottomChromeAndRightActionRail()
    {
        // Galaxy flagship portrait (1080 x 2340, status bar 96px, nav bar 126px)
        var layout = OverlaySafeZoneCalculator.CalculateLayout(
            screenWidthPx: 1080,
            screenHeightPx: 2340,
            statusBarPx: 96,
            navBarPx: 126,
            preset: OverlayPositionPreset.ShortFormSafe,
            customOffsetX: 0,
            customOffsetY: 0);

        Assert.False(layout.AnchorTop);
        Assert.InRange(layout.OffsetY, 540, 620); // ~24% of 2340px = 561px
        Assert.True(layout.MarginRightPx >= 170, $"Right rail margin too small: {layout.MarginRightPx}px");
        Assert.True(layout.MarginRightPx > layout.MarginLeftPx * 2);
        Assert.Equal(1080 - layout.MarginLeftPx - layout.MarginRightPx, layout.MaxTextWidthPx);
        Assert.True(layout.OffsetX < 0); // Shifted left so right action rail stays unobstructed
    }

    [Fact]
    public void OverlaySafeZoneCalculator_LandscapeTopSafeAndCustomClamping_BehaveSafely()
    {
        // Landscape 2340 x 1080 -> symmetric BBC width margins (~12%) and compact bottom margin (~9%)
        var landscape = OverlaySafeZoneCalculator.CalculateLayout(
            screenWidthPx: 2340,
            screenHeightPx: 1080,
            statusBarPx: 0,
            navBarPx: 48,
            preset: OverlayPositionPreset.ShortFormSafe,
            customOffsetX: 0,
            customOffsetY: 0);

        Assert.False(landscape.AnchorTop);
        Assert.Equal(landscape.MarginLeftPx, landscape.MarginRightPx);
        Assert.InRange(landscape.OffsetY, 80, 120);
        Assert.Equal(0, landscape.OffsetX);

        // TopSafe anchors below status bar
        var topSafe = OverlaySafeZoneCalculator.CalculateLayout(
            screenWidthPx: 1080,
            screenHeightPx: 2340,
            statusBarPx: 96,
            navBarPx: 126,
            preset: OverlayPositionPreset.TopSafe,
            customOffsetX: 0,
            customOffsetY: 0);
        Assert.True(topSafe.AnchorTop);
        Assert.True(topSafe.OffsetY >= 260); // ~12% below top bar/Reels tabs

        // Custom clamps out-of-bounds drag Y safely inside status/nav bars
        var customLow = OverlaySafeZoneCalculator.CalculateLayout(1080, 2340, 96, 126, OverlayPositionPreset.Custom, 12, -200);
        var customHigh = OverlaySafeZoneCalculator.CalculateLayout(1080, 2340, 96, 126, OverlayPositionPreset.Custom, 12, 5000);
        Assert.Equal(126, customLow.OffsetY);
        Assert.True(customHigh.OffsetY <= 2340 - 96 - 120);
        Assert.Equal(12, customLow.OffsetX);

        // Landscape with Portrait custom drag only (HasCustomLandscapePosition=false) falls back cleanly to Landscape BBC bottom safe zone
        var landscapeFallback = OverlaySafeZoneCalculator.CalculateLayout(
            screenWidthPx: 2340,
            screenHeightPx: 1080,
            statusBarPx: 0,
            navBarPx: 48,
            preset: OverlayPositionPreset.Custom,
            customOffsetX: -120,
            customOffsetY: 560,
            customLandscapeOffsetX: 0,
            customLandscapeOffsetY: 0,
            hasCustomLandscapePosition: false);
        Assert.Equal(0, landscapeFallback.OffsetX);
        Assert.InRange(landscapeFallback.OffsetY, 80, 120);

        // Landscape with explicit landscape drag uses and clamps independent landscape coordinates
        var landscapeCustom = OverlaySafeZoneCalculator.CalculateLayout(
            screenWidthPx: 2340,
            screenHeightPx: 1080,
            statusBarPx: 0,
            navBarPx: 48,
            preset: OverlayPositionPreset.Custom,
            customOffsetX: -120,
            customOffsetY: 560,
            customLandscapeOffsetX: 280,
            customLandscapeOffsetY: 140,
            hasCustomLandscapePosition: true);
        Assert.Equal(280, landscapeCustom.OffsetX);
        Assert.Equal(140, landscapeCustom.OffsetY);

        // Drag position clamping keeps both X and Y inside visible bounds in Portrait and Landscape
        var portraitClamped = OverlaySafeZoneCalculator.ClampDragPosition(
            nextX: 9999,
            nextY: -50,
            screenWidthPx: 1080,
            viewWidthPx: 220,
            safeZone: customLow);
        Assert.Equal((1080 / 2) - 110, portraitClamped.ClampedX);
        Assert.Equal(customLow.MinDragYPx, portraitClamped.ClampedY);

        var landscapeClamped = OverlaySafeZoneCalculator.ClampDragPosition(
            nextX: -9999,
            nextY: 5000,
            screenWidthPx: 2340,
            viewWidthPx: 300,
            safeZone: landscapeCustom);
        Assert.Equal(-((2340 / 2) - 150), landscapeClamped.ClampedX);
        Assert.Equal(landscapeCustom.MaxDragYPx, landscapeClamped.ClampedY);
    }

    [Fact]
    public void OnboardingReadinessPresenter_ProducesContextualPrimaryCtaForEveryState()
    {
        // 1. Missing overlay permission -> GrantOverlayPermission
        var missingOverlay = OnboardingReadinessPresenter.Evaluate(
            hasOverlayPermission: false,
            hasAudioPermission: true,
            hasNotificationPermission: true,
            hasVadModel: false,
            hasSttModel: false,
            hasMtModel: false,
            isPipelineRunning: false,
            audioSource: AudioSourceMode.InternalMedia,
            isDownloadingRecommended: false);
        Assert.Equal(PrimaryCtaAction.GrantOverlayPermission, missingOverlay.PrimaryCta.Action);
        Assert.False(missingOverlay.IsReadyToStart);
        Assert.Equal(4, missingOverlay.ChecklistItems.Count);

        // 2. Microphone mode without audio permission -> GrantRuntimePermissions
        var missingMic = OnboardingReadinessPresenter.Evaluate(
            hasOverlayPermission: true,
            hasAudioPermission: false,
            hasNotificationPermission: true,
            hasVadModel: true,
            hasSttModel: true,
            hasMtModel: true,
            isPipelineRunning: false,
            audioSource: AudioSourceMode.Microphone,
            isDownloadingRecommended: false);
        Assert.Equal(PrimaryCtaAction.GrantRuntimePermissions, missingMic.PrimaryCta.Action);

        // 3. Permissions OK, missing models -> InstallRecommendedBundle
        var missingModels = OnboardingReadinessPresenter.Evaluate(
            hasOverlayPermission: true,
            hasAudioPermission: true,
            hasNotificationPermission: true,
            hasVadModel: true,
            hasSttModel: false,
            hasMtModel: false,
            isPipelineRunning: false,
            audioSource: AudioSourceMode.InternalMedia,
            isDownloadingRecommended: false);
        Assert.Equal(PrimaryCtaAction.InstallRecommendedBundle, missingModels.PrimaryCta.Action);
        Assert.False(missingModels.IsReadyToStart);

        // 4. All ready -> StartSubtitles
        var ready = OnboardingReadinessPresenter.Evaluate(
            hasOverlayPermission: true,
            hasAudioPermission: true,
            hasNotificationPermission: true,
            hasVadModel: true,
            hasSttModel: true,
            hasMtModel: true,
            isPipelineRunning: false,
            audioSource: AudioSourceMode.InternalMedia,
            isDownloadingRecommended: false);
        Assert.Equal(PrimaryCtaAction.StartSubtitles, ready.PrimaryCta.Action);
        Assert.True(ready.IsReadyToStart);
        Assert.Equal(ready.TotalCount, ready.CompletedCount);

        // 5. Running -> StopSubtitles (destructive styling)
        var running = OnboardingReadinessPresenter.Evaluate(
            hasOverlayPermission: true,
            hasAudioPermission: true,
            hasNotificationPermission: true,
            hasVadModel: true,
            hasSttModel: true,
            hasMtModel: true,
            isPipelineRunning: true,
            audioSource: AudioSourceMode.InternalMedia,
            isDownloadingRecommended: false);
        Assert.Equal(PrimaryCtaAction.StopSubtitles, running.PrimaryCta.Action);
        Assert.True(running.PrimaryCta.IsDestructive);

        // 6. Required vs Optional progress separation prevents "2/4 completed" vs "Ready to start" contradiction
        var internalRequiredOnly = OnboardingReadinessPresenter.Evaluate(
            hasOverlayPermission: true,
            hasAudioPermission: false,
            hasNotificationPermission: false,
            hasVadModel: true,
            hasSttModel: true,
            hasMtModel: true,
            isPipelineRunning: false,
            audioSource: AudioSourceMode.InternalMedia,
            isDownloadingRecommended: false);
        Assert.True(internalRequiredOnly.IsReadyToStart);
        Assert.Equal(2, internalRequiredOnly.RequiredTotalCount);
        Assert.Equal(2, internalRequiredOnly.RequiredCompletedCount);

        var micRequired = OnboardingReadinessPresenter.Evaluate(
            hasOverlayPermission: true,
            hasAudioPermission: false,
            hasNotificationPermission: false,
            hasVadModel: false,
            hasSttModel: false,
            hasMtModel: false,
            isPipelineRunning: false,
            audioSource: AudioSourceMode.Microphone,
            isDownloadingRecommended: false);
        Assert.Equal(3, micRequired.RequiredTotalCount);
        Assert.Equal(1, micRequired.RequiredCompletedCount);

        // 7. Message-matched CTA reflects active viewing profile's recommended bundle
        var profileMatched = OnboardingReadinessPresenter.Evaluate(
            hasOverlayPermission: true,
            hasAudioPermission: true,
            hasNotificationPermission: true,
            hasVadModel: false,
            hasSttModel: false,
            hasMtModel: false,
            isPipelineRunning: false,
            audioSource: AudioSourceMode.Microphone,
            isDownloadingRecommended: false,
            activeProfileName: "비밀모드 · 일본어",
            recommendedBundleLabel: "일본어 최상 팩");
        Assert.Contains("일본어 최상 팩", profileMatched.PrimaryCta.Label);
        Assert.Contains("비밀모드 · 일본어", profileMatched.PrimaryCta.SupportingHint);
    }

    [Fact]
    public void ModelPresetCatalog_BuildsThreePlainLanguageScenarioBundles_AndTracksInstallAndActiveState()
    {
        var manifest = ModelManifestParser.Parse(DefaultManifestResource.ReadJson());
        var presetsEmpty = ModelPresetCatalog.BuildPresets(manifest.Models, [], ActiveModelSelection.Empty);

        Assert.Equal(5, presetsEmpty.Count);
        var jaBest = Assert.Single(presetsEmpty, p => p.Id == ModelPresetCatalog.JapaneseSecretModeBestId);
        Assert.Contains(jaBest.Models, static m => m.Id == "haas-ja-v1.0-int8");
        Assert.Contains(jaBest.Models, static m => m.Id == "hy-mt3-1.8b-q8_0");

        var jaLite = Assert.Single(presetsEmpty, p => p.Id == ModelPresetCatalog.JapaneseLiteFastId);
        Assert.Contains(jaLite.Models, static m => m.Id == "reazonspeech-k2-v2-ja-en-int8");
        Assert.Contains(jaLite.Models, static m => m.Id == "hy-mt3-1.8b-q4_k_m");

        var reels = Assert.Single(presetsEmpty, p => p.Id == ModelPresetCatalog.KoreanReelsBestId);
        Assert.Equal(3, reels.MissingModels.Count);
        Assert.False(reels.IsFullyInstalled);
        Assert.False(reels.IsFullyActive);
        Assert.False(string.IsNullOrWhiteSpace(reels.RationaleHint));
        Assert.False(string.IsNullOrWhiteSpace(reels.LimitationHint));
        Assert.True(reels.TotalRequiredBytes > 2_000_000_000L);

        // Mark all 3 models of Korean Reels preset as installed & active
        var installed = reels.Models
            .Select(m => new InstalledModelRecord(
                m.Id, m.Category, m.EngineType, m.Version,
                $"/models/{m.Id}/{m.FileName}", new Dictionary<string, string>(),
                DateTimeOffset.UtcNow, m.TotalRequiredBytes, false))
            .ToList();
        var active = new ActiveModelSelection("silero-vad-int8", "whisper-large-v3-turbo-int8", "hy-mt1.5-1.8b-q6_k");

        var presetsReady = ModelPresetCatalog.BuildPresets(manifest.Models, installed, active);
        var reelsReady = Assert.Single(presetsReady, p => p.Id == ModelPresetCatalog.KoreanReelsBestId);
        Assert.Empty(reelsReady.MissingModels);
        Assert.True(reelsReady.IsFullyInstalled);
        Assert.True(reelsReady.IsFullyActive);

        // Category filter and installed total size helpers
        var allCards = ModelCatalogPresenter.BuildCards(manifest.Models, installed, active);
        var sttOnly = ModelCatalogPresenter.FilterByCategory(allCards, ModelCategory.Stt);
        Assert.Equal(7, sttOnly.Count);
        Assert.All(sttOnly, c => Assert.Equal(ModelCategory.Stt, c.Descriptor.Category));
        Assert.Equal(allCards.Count, ModelCatalogPresenter.FilterByCategory(allCards, null).Count);
        Assert.Equal(reels.TotalRequiredBytes, ModelCatalogPresenter.CalculateInstalledTotalBytes(installed));
    }

    [Fact]
    public void OverlayStyleSettings_NewErgonomicDefaultsAndWithUpdates_PreserveBackwardsCompatibility()
    {
        var defaults = new OverlayStyleSettings();
        Assert.Equal(SubtitleThemePreset.CinemaScrim, defaults.ThemePreset);
        Assert.Equal(OverlayPositionPreset.ShortFormSafe, defaults.PositionPreset);
        Assert.Equal(BilingualLineOrder.KoreanTop, defaults.BilingualOrder);

        var updated = defaults with
        {
            ThemePreset = SubtitleThemePreset.HighContrastYellow,
            PositionPreset = OverlayPositionPreset.TopSafe,
            BilingualOrder = BilingualLineOrder.OriginalTop
        };

        Assert.Equal(SubtitleThemePreset.HighContrastYellow, updated.ThemePreset);
        Assert.Equal(OverlayPositionPreset.TopSafe, updated.PositionPreset);
        Assert.Equal(BilingualLineOrder.OriginalTop, updated.BilingualOrder);
    }
}
