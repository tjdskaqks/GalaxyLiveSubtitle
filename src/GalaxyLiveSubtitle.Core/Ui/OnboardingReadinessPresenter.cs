using GalaxyLiveSubtitle.Core.Audio;

namespace GalaxyLiveSubtitle.Core.Ui;

public enum PrimaryCtaAction
{
    GrantOverlayPermission = 0,
    GrantRuntimePermissions = 1,
    InstallRecommendedBundle = 2,
    StartSubtitles = 3,
    StopSubtitles = 4
}

public sealed record ReadinessChecklistItem(
    string Id,
    string Title,
    string StatusText,
    bool IsCompleted,
    PrimaryCtaAction FixAction,
    string FixButtonLabel);

public sealed record PrimaryCtaViewState(
    PrimaryCtaAction Action,
    string Label,
    string SupportingHint,
    bool IsDestructive,
    bool IsBusy);

public sealed record OnboardingReadinessState(
    IReadOnlyList<ReadinessChecklistItem> ChecklistItems,
    int CompletedCount,
    int TotalCount,
    bool IsReadyToStart,
    PrimaryCtaViewState PrimaryCta);

/// <summary>
/// Progressive readiness checklist and state-driven contextual CTA evaluator grounded in
/// Amershi et al. (CHI '19 G1/G11), Google PAIR staged onboarding, and NN/g anti-disabled-button guidance.
/// </summary>
public static class OnboardingReadinessPresenter
{
    public static OnboardingReadinessState Evaluate(
        bool hasOverlayPermission,
        bool hasAudioPermission,
        bool hasNotificationPermission,
        bool hasVadModel,
        bool hasSttModel,
        bool hasMtModel,
        bool isPipelineRunning,
        AudioSourceMode audioSource,
        bool isDownloadingRecommended)
    {
        var modelsReady = hasVadModel && hasSttModel && hasMtModel;
        var installedParts = (hasVadModel ? 1 : 0) + (hasSttModel ? 1 : 0) + (hasMtModel ? 1 : 0);
        var modeLabel = audioSource == AudioSourceMode.Microphone ? "마이크 통역" : "내부 동영상";

        ReadinessChecklistItem[] items =
        [
            new(
                Id: "overlay",
                Title: "다른 앱 위에 자막 표시 권한",
                StatusText: hasOverlayPermission ? "허용 완료" : "동영상 위에 자막을 띄우려면 필요해요",
                IsCompleted: hasOverlayPermission,
                FixAction: PrimaryCtaAction.GrantOverlayPermission,
                FixButtonLabel: "허용"),
            new(
                Id: "audio",
                Title: "오디오 캡처 권한",
                StatusText: hasAudioPermission ? "허용 완료" : "음성 인식 및 마이크 통역에 필요해요",
                IsCompleted: hasAudioPermission,
                FixAction: PrimaryCtaAction.GrantRuntimePermissions,
                FixButtonLabel: "허용"),
            new(
                Id: "notifications",
                Title: "상태바 제어 알림 권한",
                StatusText: hasNotificationPermission ? "허용 완료" : "실행 중 빠른 위치 이동·버블 축소에 필요해요",
                IsCompleted: hasNotificationPermission,
                FixAction: PrimaryCtaAction.GrantRuntimePermissions,
                FixButtonLabel: "허용"),
            new(
                Id: "models",
                Title: "온디바이스 AI 모델 3종 (VAD · STT · 번역)",
                StatusText: modelsReady
                    ? "3/3 준비 완료 (외부 서버 전송 없음)"
                    : $"{installedParts}/3 설치됨 — 추천 조합을 원터치로 받을 수 있어요",
                IsCompleted: modelsReady,
                FixAction: PrimaryCtaAction.InstallRecommendedBundle,
                FixButtonLabel: "추천 설치")
        ];

        var completedCount = items.Count(static i => i.IsCompleted);
        var audioRequiredNow = audioSource == AudioSourceMode.Microphone;
        var isReadyToStart = hasOverlayPermission && modelsReady && (!audioRequiredNow || hasAudioPermission);

        PrimaryCtaViewState cta;
        if (isPipelineRunning)
        {
            cta = new PrimaryCtaViewState(
                Action: PrimaryCtaAction.StopSubtitles,
                Label: "실시간 자막 중지",
                SupportingHint: $"[{modeLabel}] 100% 온디바이스 실시간 자막 실행 중",
                IsDestructive: true,
                IsBusy: false);
        }
        else if (!hasOverlayPermission)
        {
            cta = new PrimaryCtaViewState(
                Action: PrimaryCtaAction.GrantOverlayPermission,
                Label: "1단계: 오버레이 권한 허용하기",
                SupportingHint: "영상 플레이어 위에 자막을 띄우려면 권한이 먼저 필요해요.",
                IsDestructive: false,
                IsBusy: false);
        }
        else if (audioRequiredNow && !hasAudioPermission)
        {
            cta = new PrimaryCtaViewState(
                Action: PrimaryCtaAction.GrantRuntimePermissions,
                Label: "마이크 통역 권한 허용하기",
                SupportingHint: "현재 '마이크 통역' 모드입니다. 오디오 권한을 허용해 주세요.",
                IsDestructive: false,
                IsBusy: false);
        }
        else if (!modelsReady)
        {
            cta = new PrimaryCtaViewState(
                Action: PrimaryCtaAction.InstallRecommendedBundle,
                Label: isDownloadingRecommended ? "추천 모델 설치 진행 중..." : "추천 3종 모델 원터치 설치하기",
                SupportingHint: isDownloadingRecommended
                    ? "백그라운드에서 다운로드·SHA-256 검증을 진행하고 있어요."
                    : "릴스·BGM에 강한 Whisper Turbo + HY-MT 1.5 조합을 바로 준비해요.",
                IsDestructive: false,
                IsBusy: isDownloadingRecommended);
        }
        else
        {
            cta = new PrimaryCtaViewState(
                Action: PrimaryCtaAction.StartSubtitles,
                Label: $"실시간 자막 시작 ({modeLabel})",
                SupportingHint: "모든 준비 완료 · 클라우드 전송 없이 기기 내에서 바로 시작합니다.",
                IsDestructive: false,
                IsBusy: false);
        }

        return new OnboardingReadinessState(
            ChecklistItems: items,
            CompletedCount: completedCount,
            TotalCount: items.Length,
            IsReadyToStart: isReadyToStart,
            PrimaryCta: cta);
    }
}
