using Android.App;
using Android.Content;
using Android.Provider;
using Android.Service.QuickSettings;
using GalaxyLiveSubtitle.Android.Activities;
using GalaxyLiveSubtitle.Android.Runtime;
using GalaxyLiveSubtitle.Core.Ui;

namespace GalaxyLiveSubtitle.Android.Services;

/// <summary>
/// Samsung Galaxy Quick Settings one-tap tile toggling real-time on-device subtitles.
/// Uses API 34+ PendingIntent overload for StartActivityAndCollapse with API 29-33 fallback.
/// </summary>
[Service(
    Name = "com.galaxylivesubtitle.app.SubtitleTileService",
    Exported = true,
    Label = "실시간 번역 자막",
    Permission = global::Android.Manifest.Permission.BindQuickSettingsTile)]
[IntentFilter(["android.service.quicksettings.action.QS_TILE"])]
[MetaData(ActiveTileMetaData, Value = "true")]
public sealed class SubtitleTileService : TileService
{
    public const string ActiveTileMetaData = "android.service.quicksettings.ACTIVE_TILE";

    public override void OnStartListening()
    {
        base.OnStartListening();
        var host = SubtitleRuntimeHost.GetOrCreate(this);
        SyncTileVisuals(host);

        _ = Task.Run(async () =>
        {
            try
            {
                await host.RefreshInstalledModelsSnapshotAsync().ConfigureAwait(false);
                SyncTileVisuals(host);
            }
            catch
            {
                // Ignore transient registry read errors on tile refresh.
            }
        });
    }

    public override void OnClick()
    {
        base.OnClick();

        var host = SubtitleRuntimeHost.GetOrCreate(this);
        var hasOverlayPermission = Settings.CanDrawOverlays(this);
        var hasRequiredModels = host.HasRequiredModelsInstalled;

        var action = QuickTileStateController.EvaluateTap(
            isServiceRunning: host.IsRunning,
            hasOverlayPermission: hasOverlayPermission,
            hasRequiredModelsInstalled: hasRequiredModels);

        switch (action)
        {
            case QuickTileAction.StopOverlayService:
                StartService(AudioCaptureForegroundService.CreateStopIntent(this));
                UpdateTileState(isRunning: false, hasOverlayPermission, hasRequiredModels);
                break;

            case QuickTileAction.RequestOverlayPermission:
                var overlayIntent = new Intent(
                    Settings.ActionManageOverlayPermission,
                    global::Android.Net.Uri.Parse($"package:{PackageName}"));
                overlayIntent.AddFlags(ActivityFlags.NewTask);
                LaunchActivityAndCollapseCompat(overlayIntent, requestCode: 201);
                break;

            case QuickTileAction.OpenModelSetup:
                var settingsIntent = new Intent(this, typeof(SettingsActivity));
                settingsIntent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
                LaunchActivityAndCollapseCompat(settingsIntent, requestCode: 202);
                break;

            case QuickTileAction.LaunchMediaProjectionConsent:
                var trampolineIntent = new Intent(this, typeof(MediaProjectionTrampolineActivity));
                trampolineIntent.AddFlags(ActivityFlags.NewTask);
                LaunchActivityAndCollapseCompat(trampolineIntent, requestCode: 203);
                break;
        }
    }

    private void SyncTileVisuals(SubtitleRuntimeHost host)
    {
        var hasOverlayPermission = Settings.CanDrawOverlays(this);
        UpdateTileState(host.IsRunning, hasOverlayPermission, host.HasRequiredModelsInstalled);
    }

    private void UpdateTileState(bool isRunning, bool hasOverlayPermission, bool hasRequiredModels)
    {
        var tile = QsTile;
        if (tile is null)
        {
            return;
        }

        tile.State = isRunning ? TileState.Active : TileState.Inactive;
        tile.Label = QuickTileStateController.GetTileLabel(isRunning);
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            tile.Subtitle = QuickTileStateController.GetTileSubtitle(
                isRunning,
                hasOverlayPermission,
                hasRequiredModels);
        }

        tile.UpdateTile();
    }

    private void LaunchActivityAndCollapseCompat(Intent intent, int requestCode)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
        {
            var pendingIntent = PendingIntent.GetActivity(
                this,
                requestCode,
                intent,
                PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
            StartActivityAndCollapse(pendingIntent);
            return;
        }

#pragma warning disable CA1422
        StartActivityAndCollapse(intent);
#pragma warning restore CA1422
    }
}
