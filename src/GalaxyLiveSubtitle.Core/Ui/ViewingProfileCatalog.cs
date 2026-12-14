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
            Title: "비밀모드 · 일본어 영상 (팝업 없음)",
            ShortChipLabel: "🔒 비밀모드·일본어",
            Description: "삼성 브라우저 비밀모드·동영상앱 전용: 화면 녹화 팝업 없이 스피커 수음(+자동 증폭)으로 즉시 시작하고 일본어 인식과 한국어 상단 자막을 고정합니다.",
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
            Title: "일반 영상 (유튜브 · 다국어 자동)",
            ShortChipLabel: "🌐 일반 영상",
            Description: "유튜브·일반 웹플레이어 내부 오디오를 직접 캡처하며, DRM·비밀모드 감지 시 3초 내 자동으로 마이크로 전환합니다.",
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
            Title: "한국어 릴스 · 쇼츠 전용",
            ShortChipLabel: "🇰🇷 한국어 릴스",
            Description: "세로 9:16 숏폼 안전 영역(하단 24%·우측 레일 회피)과 한국어 원문 전용 모드로 번역 지연을 0ms로 줄입니다.",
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
            Description: "외부 음성·강의를 초고속 프리셋과 마이크로 실시간 이중 자막 통역합니다.",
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
