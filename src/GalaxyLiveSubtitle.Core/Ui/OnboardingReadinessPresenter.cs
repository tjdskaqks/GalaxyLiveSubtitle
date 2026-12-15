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
    string FixButtonLabel,
    bool IsRequired = true);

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
    PrimaryCtaViewState PrimaryCta)
{
    public int RequiredCompletedCount => ChecklistItems.Count(static i => i.IsRequired && i.IsCompleted);

    public int RequiredTotalCount => ChecklistItems.Count(static i => i.IsRequired);
}

/// <summary>
/// Progressive readiness checklist and state-driven contextual CTA evaluator grounded in
/// Amershi et al. (CHI '19 G1/G11), Google PAIR staged onboarding, NN/g anti-disabled-button guidance,
/// and Corey Haines Onboarding CRO (Permission Priming, Zero-Risk reassurance, Message Match, Endowed Progress).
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
        bool isDownloadingRecommended,
        string? activeProfileName = null,
        string? recommendedBundleLabel = null)
    {
        var modelsReady = hasVadModel && hasSttModel && hasMtModel;
        var installedParts = (hasVadModel ? 1 : 0) + (hasSttModel ? 1 : 0) + (hasMtModel ? 1 : 0);
        var modeLabel = audioSource == AudioSourceMode.Microphone ? "마이크 통역" : "내부 동영상";
        var audioRequiredNow = audioSource == AudioSourceMode.Microphone;

        ReadinessChecklistItem[] items =
        [
            new(
                Id: "overlay",
                Title: "영상 위에 자막 띄우기",
                StatusText: hasOverlayPermission
                    ? "허용 완료"
                    : "필수 · 자막 창만 띄우며 화면을 저장·전송하지 않아요",
                IsCompleted: hasOverlayPermission,
                FixAction: PrimaryCtaAction.GrantOverlayPermission,
                FixButtonLabel: "허용",
                IsRequired: true),
            new(
                Id: "audio",
                Title: "소리 듣기 권한",
                StatusText: hasAudioPermission
                    ? "허용 완료"
                    : audioRequiredNow
                        ? "필수 · 마이크 통역에 필요해요 (녹음 저장 안 함)"
                        : "선택 · 보안 영상 자동 전환 및 마이크 통역용 (녹음 안 함)",
                IsCompleted: hasAudioPermission,
                FixAction: PrimaryCtaAction.GrantRuntimePermissions,
                FixButtonLabel: "허용",
                IsRequired: audioRequiredNow),
            new(
                Id: "notifications",
                Title: "상단바 빠른 제어 알림",
                StatusText: hasNotificationPermission
                    ? "허용 완료"
                    : "선택 · 영상 시청 중 바로 자막을 숨기거나 끌 수 있어요",
                IsCompleted: hasNotificationPermission,
                FixAction: PrimaryCtaAction.GrantRuntimePermissions,
                FixButtonLabel: "허용",
                IsRequired: false),
            new(
                Id: "models",
                Title: "오프라인 자막 AI 팩",
                StatusText: modelsReady
                    ? "3/3 준비 완료 · 인터넷 없이 평생 사용"
                    : $"{installedParts}/3 준비됨 · 최초 1회만 받으면 오프라인으로 동작해요",
                IsCompleted: modelsReady,
                FixAction: PrimaryCtaAction.InstallRecommendedBundle,
                FixButtonLabel: "원터치 설치",
                IsRequired: true)
        ];

        var completedCount = items.Count(static i => i.IsCompleted);
        var isReadyToStart = hasOverlayPermission && modelsReady && (!audioRequiredNow || hasAudioPermission);
        var requiredTotal = audioRequiredNow ? 3 : 2;
        var bundleName = string.IsNullOrWhiteSpace(recommendedBundleLabel)
            ? "추천 자막 AI 팩"
            : recommendedBundleLabel.Trim();

        PrimaryCtaViewState cta;
        if (isPipelineRunning)
        {
            cta = new PrimaryCtaViewState(
                Action: PrimaryCtaAction.StopSubtitles,
                Label: "실시간 자막 중지",
                SupportingHint: $"[{modeLabel}] 100% 기기 내 처리 중 · 외부 서버 전송 0%",
                IsDestructive: true,
                IsBusy: false);
        }
        else if (!hasOverlayPermission)
        {
            cta = new PrimaryCtaViewState(
                Action: PrimaryCtaAction.GrantOverlayPermission,
                Label: $"1/{requiredTotal} · 영상 위에 자막 띄우기 허용",
                SupportingHint: "설정에서 스위치 한 번만 켜면 돼요. 화면은 기록·전송하지 않아요.",
                IsDestructive: false,
                IsBusy: false);
        }
        else if (audioRequiredNow && !hasAudioPermission)
        {
            cta = new PrimaryCtaViewState(
                Action: PrimaryCtaAction.GrantRuntimePermissions,
                Label: $"2/{requiredTotal} · 마이크 소리 듣기 권한 허용",
                SupportingHint: "현재 '마이크 통역' 모드예요. 녹음 파일은 저장·전송하지 않아요.",
                IsDestructive: false,
                IsBusy: false);
        }
        else if (!modelsReady)
        {
            var stepNum = requiredTotal;
            var profileContext = string.IsNullOrWhiteSpace(activeProfileName)
                ? string.Empty
                : $"[{activeProfileName.Trim()}] ";
            cta = new PrimaryCtaViewState(
                Action: PrimaryCtaAction.InstallRecommendedBundle,
                Label: isDownloadingRecommended
                    ? "자막 AI 팩 다운로드 중..."
                    : $"{stepNum}/{requiredTotal} · {bundleName} 한 번에 받기",
                SupportingHint: isDownloadingRecommended
                    ? "안전한 파일인지 확인하며 받고 있어요. 다른 앱을 써도 계속 진행돼요."
                    : $"{profileContext}최초 1회 다운로드(Wi-Fi 권장) · 완료되면 비행기 모드에서도 바로 동작해요.",
                IsDestructive: false,
                IsBusy: isDownloadingRecommended);
        }
        else
        {
            cta = new PrimaryCtaViewState(
                Action: PrimaryCtaAction.StartSubtitles,
                Label: $"지금 자막 켜기 ({modeLabel})",
                SupportingHint: "준비 끝! 보고 있는 영상 위에 실시간 한국어 자막이 바로 떠요 (전송 0%).",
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
