using GalaxyLiveSubtitle.Core.Audio;

namespace GalaxyLiveSubtitle.Core.Ui;

public enum QuickTileAction
{
    StopOverlayService = 0,
    RequestOverlayPermission,
    OpenModelSetup,
    LaunchMediaProjectionConsent,
    StartMicrophoneCapture
}

public static class QuickTileStateController
{
    public const string LabelActive = "실시간 자막 ON";
    public const string LabelInactive = "실시간 자막 OFF";
    public const string StatusPermissionRequired = "권한 필요";
    public const string StatusModelSetupRequired = "모델 설치 필요";

    public static QuickTileAction EvaluateTap(
        bool isServiceRunning,
        bool hasOverlayPermission,
        bool hasRequiredModelsInstalled)
        => EvaluateTap(isServiceRunning, hasOverlayPermission, hasRequiredModelsInstalled, AudioSourceMode.InternalMedia);

    public static QuickTileAction EvaluateTap(
        bool isServiceRunning,
        bool hasOverlayPermission,
        bool hasRequiredModelsInstalled,
        AudioSourceMode audioSource)
    {
        if (isServiceRunning)
        {
            return QuickTileAction.StopOverlayService;
        }

        if (!hasOverlayPermission)
        {
            return QuickTileAction.RequestOverlayPermission;
        }

        if (!hasRequiredModelsInstalled)
        {
            return QuickTileAction.OpenModelSetup;
        }

        return audioSource == AudioSourceMode.Microphone
            ? QuickTileAction.StartMicrophoneCapture
            : QuickTileAction.LaunchMediaProjectionConsent;
    }

    public static string GetTileLabel(bool isServiceRunning)
        => isServiceRunning ? LabelActive : LabelInactive;

    public static string GetTileSubtitle(
        bool isServiceRunning,
        bool hasOverlayPermission,
        bool hasRequiredModelsInstalled)
    {
        if (isServiceRunning)
        {
            return LabelActive;
        }

        if (!hasOverlayPermission)
        {
            return StatusPermissionRequired;
        }

        if (!hasRequiredModelsInstalled)
        {
            return StatusModelSetupRequired;
        }

        return LabelInactive;
    }
}
