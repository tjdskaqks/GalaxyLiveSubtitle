using GalaxyLiveSubtitle.Core.Ui;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Ui;

public sealed class QuickTileStateControllerTests
{
    [Theory]
    [InlineData(true, true, true, QuickTileAction.StopOverlayService)]
    [InlineData(true, false, false, QuickTileAction.StopOverlayService)]
    [InlineData(false, false, true, QuickTileAction.RequestOverlayPermission)]
    [InlineData(false, false, false, QuickTileAction.RequestOverlayPermission)]
    [InlineData(false, true, false, QuickTileAction.OpenModelSetup)]
    [InlineData(false, true, true, QuickTileAction.LaunchMediaProjectionConsent)]
    public void EvaluateTap_ResolvesExpectedActionByPriority(
        bool isServiceRunning,
        bool hasOverlayPermission,
        bool hasRequiredModelsInstalled,
        QuickTileAction expectedAction)
    {
        var action = QuickTileStateController.EvaluateTap(
            isServiceRunning,
            hasOverlayPermission,
            hasRequiredModelsInstalled);

        Assert.Equal(expectedAction, action);
    }

    [Theory]
    [InlineData(true, "실시간 자막 ON")]
    [InlineData(false, "실시간 자막 OFF")]
    public void GetTileLabel_ReturnsExpectedKoreanLabel(bool isServiceRunning, string expectedLabel)
    {
        var label = QuickTileStateController.GetTileLabel(isServiceRunning);

        Assert.Equal(expectedLabel, label);
    }

    [Theory]
    [InlineData(true, true, true, "실시간 자막 ON")]
    [InlineData(true, false, false, "실시간 자막 ON")]
    [InlineData(false, false, true, "권한 필요")]
    [InlineData(false, false, false, "권한 필요")]
    [InlineData(false, true, false, "모델 설치 필요")]
    [InlineData(false, true, true, "실시간 자막 OFF")]
    public void GetTileSubtitle_ReturnsExpectedKoreanStatusText(
        bool isServiceRunning,
        bool hasOverlayPermission,
        bool hasRequiredModelsInstalled,
        string expectedSubtitle)
    {
        var subtitle = QuickTileStateController.GetTileSubtitle(
            isServiceRunning,
            hasOverlayPermission,
            hasRequiredModelsInstalled);

        Assert.Equal(expectedSubtitle, subtitle);
    }

    [Theory]
    [InlineData(Core.Audio.AudioSourceMode.InternalMedia, QuickTileAction.LaunchMediaProjectionConsent)]
    [InlineData(Core.Audio.AudioSourceMode.Microphone, QuickTileAction.StartMicrophoneCapture)]
    public void EvaluateTap_WithAudioSourceMode_RoutesMicrophoneDirectlyWithoutMediaProjection(
        Core.Audio.AudioSourceMode audioSource,
        QuickTileAction expectedAction)
    {
        var action = QuickTileStateController.EvaluateTap(
            isServiceRunning: false,
            hasOverlayPermission: true,
            hasRequiredModelsInstalled: true,
            audioSource: audioSource);

        Assert.Equal(expectedAction, action);
    }
}
