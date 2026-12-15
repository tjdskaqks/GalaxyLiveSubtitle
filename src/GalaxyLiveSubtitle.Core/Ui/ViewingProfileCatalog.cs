using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Core.Inference;

namespace GalaxyLiveSubtitle.Core.Ui;

public sealed record ViewingProfile(
    string Id,
    string Title,
    string ShortChipLabel,
    string Description,
    string RecommendedModelPresetId,
    AudioSourceMode AudioSource,
    SpokenLanguageHint LanguageHint,
    SubtitleDisplayMode DisplayMode,
    BilingualLineOrder BilingualOrder,
    OverlayPositionPreset PositionPreset,
    PerformancePreset Preset,
    bool MicrophoneSpeakerBoost,
    bool AutoFallbackToMicrophone)
{
    public SubtitleRuntimePreferences ApplyToPreferences(SubtitleRuntimePreferences current)
    {
        ArgumentNullException.ThrowIfNull(current);
        return current with
        {
            AudioSource = AudioSource,
            LanguageHint = LanguageHint,
            Preset = Preset,
            MicrophoneSpeakerBoost = MicrophoneSpeakerBoost,
            AutoFallbackToMicrophone = AutoFallbackToMicrophone
        };
    }

    public OverlayStyleSettings ApplyToStyle(OverlayStyleSettings current)
    {
        ArgumentNullException.ThrowIfNull(current);
        return current with
        {
            DisplayMode = DisplayMode,
            BilingualOrder = BilingualOrder,
            PositionPreset = PositionPreset,
            OffsetX = 0
        };
    }
}

/// <summary>
/// One-tap viewing profiles tailored for everyday Galaxy usage, including Samsung Internet
/// Secret Mode Japanese video watching with zero MediaProjection popup and instant Quick Tile launch.
/// </summary>
public static class ViewingProfileCatalog
{
    public const string SecretModeJapaneseId = "secret-mode-japanese";
    public const string GeneralMediaAutoId = "general-media-auto";
    public const string KoreanReelsShortsId = "korean-reels-shorts";
    public const string LiveMicInterpretId = "live-mic-interpret";

    public static IReadOnlyList<ViewingProfile> Profiles { get; } =
    [
        new(
            Id: SecretModeJapaneseId,
            Title: "비밀모드 · 일본어 (팝업 없이 즉시)",
            ShortChipLabel: "🔒 비밀모드·일본어",
            Description: "삼성 브라우저 비밀모드에서 녹화 확인창 없이 바로 켜져요. 작은 스피커 소리도 자동 증폭해 한국어 자막을 띄웁니다.",
            RecommendedModelPresetId: ModelPresetCatalog.JapaneseSecretModeBestId,
            AudioSource: AudioSourceMode.Microphone,
            LanguageHint: SpokenLanguageHint.Ja,
            DisplayMode: SubtitleDisplayMode.Bilingual,
            BilingualOrder: BilingualLineOrder.KoreanTop,
            PositionPreset: OverlayPositionPreset.StandardBottom,
            Preset: PerformancePreset.Balanced,
            MicrophoneSpeakerBoost: true,
            AutoFallbackToMicrophone: true),
        new(
            Id: GeneralMediaAutoId,
            Title: "유튜브 · 일반 영상 (자동 언어)",
            ShortChipLabel: "🌐 일반 영상",
            Description: "기기 소리를 바로 번역해요. 보안 영상에서 소리가 막히면 3초 안에 자동으로 마이크 모드로 이어집니다.",
            RecommendedModelPresetId: ModelPresetCatalog.KoreanReelsBestId,
            AudioSource: AudioSourceMode.InternalMedia,
            LanguageHint: SpokenLanguageHint.Auto,
            DisplayMode: SubtitleDisplayMode.Bilingual,
            BilingualOrder: BilingualLineOrder.KoreanTop,
            PositionPreset: OverlayPositionPreset.StandardBottom,
            Preset: PerformancePreset.Balanced,
            MicrophoneSpeakerBoost: true,
            AutoFallbackToMicrophone: true),
        new(
            Id: KoreanReelsShortsId,
            Title: "한국어 릴스 · 쇼츠",
            ShortChipLabel: "🇰🇷 한국어 릴스",
            Description: "좋아요·댓글 버튼을 가리지 않는 위치에 한국어 자막을 번역 대기 없이 바로 띄워요.",
            RecommendedModelPresetId: ModelPresetCatalog.KoreanReelsBestId,
            AudioSource: AudioSourceMode.InternalMedia,
            LanguageHint: SpokenLanguageHint.Ko,
            DisplayMode: SubtitleDisplayMode.OriginalOnly,
            BilingualOrder: BilingualLineOrder.KoreanTop,
            PositionPreset: OverlayPositionPreset.ShortFormSafe,
            Preset: PerformancePreset.Balanced,
            MicrophoneSpeakerBoost: true,
            AutoFallbackToMicrophone: true),
        new(
            Id: LiveMicInterpretId,
            Title: "현장 · 강의 실시간 통역",
            ShortChipLabel: "🎙️ 현장 통역",
            Description: "주변 목소리를 마이크로 듣고 원문과 한국어 번역을 가장 빠른 속도로 함께 보여줘요.",
            RecommendedModelPresetId: ModelPresetCatalog.UltraFastLiteId,
            AudioSource: AudioSourceMode.Microphone,
            LanguageHint: SpokenLanguageHint.Auto,
            DisplayMode: SubtitleDisplayMode.Bilingual,
            BilingualOrder: BilingualLineOrder.KoreanTop,
            PositionPreset: OverlayPositionPreset.StandardBottom,
            Preset: PerformancePreset.UltraFast,
            MicrophoneSpeakerBoost: true,
            AutoFallbackToMicrophone: true)
    ];

    public static ViewingProfile? GetById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return Profiles.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    public static string? MatchActiveProfileId(
        SubtitleRuntimePreferences preferences,
        OverlayStyleSettings style)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        ArgumentNullException.ThrowIfNull(style);

        foreach (var profile in Profiles)
        {
            if (profile.AudioSource == preferences.AudioSource
                && profile.LanguageHint == preferences.LanguageHint
                && profile.Preset == preferences.Preset
                && profile.MicrophoneSpeakerBoost == preferences.MicrophoneSpeakerBoost
                && profile.DisplayMode == style.DisplayMode
                && profile.BilingualOrder == style.BilingualOrder
                && profile.PositionPreset == style.PositionPreset)
            {
                return profile.Id;
            }
        }

        return null;
    }
}
