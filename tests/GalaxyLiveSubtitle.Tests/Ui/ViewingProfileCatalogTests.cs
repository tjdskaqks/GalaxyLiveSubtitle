using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Core.Inference;
using GalaxyLiveSubtitle.Core.Ui;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Ui;

public sealed class ViewingProfileCatalogTests
{
    [Fact]
    public void Profiles_ContainsFourCuratedProfilesIncludingSecretModeJapanese()
    {
        Assert.Equal(4, ViewingProfileCatalog.Profiles.Count);

        var ids = ViewingProfileCatalog.Profiles.Select(static p => p.Id).ToArray();
        Assert.Contains(ViewingProfileCatalog.SecretModeJapaneseId, ids);
        Assert.Contains(ViewingProfileCatalog.GeneralMediaAutoId, ids);
        Assert.Contains(ViewingProfileCatalog.KoreanReelsShortsId, ids);
        Assert.Contains(ViewingProfileCatalog.LiveMicInterpretId, ids);

        foreach (var profile in ViewingProfileCatalog.Profiles)
        {
            Assert.False(string.IsNullOrWhiteSpace(profile.Title));
            Assert.False(string.IsNullOrWhiteSpace(profile.ShortChipLabel));
            Assert.False(string.IsNullOrWhiteSpace(profile.Description));
            Assert.False(string.IsNullOrWhiteSpace(profile.RecommendedModelPresetId));
        }
    }

    [Fact]
    public void SecretModeJapaneseProfile_AppliesZeroPopupMicJapaneseConfigAndMatchesBack()
    {
        var profile = ViewingProfileCatalog.GetById(ViewingProfileCatalog.SecretModeJapaneseId);
        Assert.NotNull(profile);
        Assert.Equal(ModelPresetCatalog.JapaneseSecretModeBestId, profile.RecommendedModelPresetId);

        var updatedPrefs = profile.ApplyToPreferences(SubtitleRuntimePreferences.Default);
        var updatedStyle = profile.ApplyToStyle(OverlayStyleSettings.Default);

        Assert.Equal(AudioSourceMode.Microphone, updatedPrefs.AudioSource);
        Assert.Equal(SpokenLanguageHint.Ja, updatedPrefs.LanguageHint);
        Assert.True(updatedPrefs.MicrophoneSpeakerBoost);
        Assert.True(updatedPrefs.AutoFallbackToMicrophone);
        Assert.Equal(PerformancePreset.Balanced, updatedPrefs.Preset);

        Assert.Equal(SubtitleDisplayMode.Bilingual, updatedStyle.DisplayMode);
        Assert.Equal(BilingualLineOrder.KoreanTop, updatedStyle.BilingualOrder);
        Assert.Equal(OverlayPositionPreset.StandardBottom, updatedStyle.PositionPreset);

        Assert.Equal(
            ViewingProfileCatalog.SecretModeJapaneseId,
            ViewingProfileCatalog.MatchActiveProfileId(updatedPrefs, updatedStyle));

        // Customizing language hint breaks exact profile match -> null
        var customized = updatedPrefs with { LanguageHint = SpokenLanguageHint.En };
        Assert.Null(ViewingProfileCatalog.MatchActiveProfileId(customized, updatedStyle));
    }

    [Fact]
    public void AllProfiles_RoundTripMatchActiveProfileId()
    {
        foreach (var profile in ViewingProfileCatalog.Profiles)
        {
            var prefs = profile.ApplyToPreferences(SubtitleRuntimePreferences.Default);
            var style = profile.ApplyToStyle(OverlayStyleSettings.Default);

            Assert.Equal(profile.Id, ViewingProfileCatalog.MatchActiveProfileId(prefs, style));
        }
    }
}
