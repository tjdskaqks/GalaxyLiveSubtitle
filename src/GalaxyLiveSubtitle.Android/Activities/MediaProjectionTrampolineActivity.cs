using Android.App;
using Android.Content;
using Android.Media.Projection;
using Android.OS;
using Android.Provider;
using Android.Runtime;
using Android.Widget;
using GalaxyLiveSubtitle.Android.Platform;
using GalaxyLiveSubtitle.Android.Services;

namespace GalaxyLiveSubtitle.Android.Activities;

/// <summary>
/// Translucent trampoline activity that requests Android MediaProjection consent
/// and forwards the granted token directly to <see cref="AudioCaptureForegroundService"/>.
/// </summary>
[Activity(
    Name = "com.galaxylivesubtitle.app.MediaProjectionTrampolineActivity",
    Exported = false,
    Theme = "@android:style/Theme.Translucent.NoTitleBar",
    ExcludeFromRecents = true)]
public sealed class MediaProjectionTrampolineActivity : Activity
{
    private const int RequestCodeMediaProjection = 9001;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        if (!Settings.CanDrawOverlays(this))
        {
            Toast.MakeText(this, "다른 앱 위에 표시 권한이 필요합니다.", ToastLength.Short)?.Show();
            StartActivity(AndroidUiFactory.CreateOverlayPermissionIntent(this));
            Finish();
            return;
        }

        var projectionManager = GetSystemService(MediaProjectionService).JavaCast<MediaProjectionManager>();
        if (projectionManager is null)
        {
            Toast.MakeText(this, "MediaProjection 서비스를 사용할 수 없습니다.", ToastLength.Short)?.Show();
            Finish();
            return;
        }

        // On Android 14+ (API 34+), default to capturing the entire display rather than locking to a single app,
        // so switching from Samsung Internet web player to Samsung Video Player / PiP never drops audio capture.
        var captureIntent = OperatingSystem.IsAndroidVersionAtLeast(34)
            ? projectionManager.CreateScreenCaptureIntent(MediaProjectionConfig.CreateConfigForDefaultDisplay())
            : projectionManager.CreateScreenCaptureIntent();
#pragma warning disable CA1422
        StartActivityForResult(captureIntent, RequestCodeMediaProjection);
#pragma warning restore CA1422
    }

#pragma warning disable CA1422
    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
#pragma warning restore CA1422

        if (requestCode == RequestCodeMediaProjection)
        {
            if (resultCode == Result.Ok && data is not null)
            {
                var serviceIntent = AudioCaptureForegroundService.CreateStartIntent(this, (int)resultCode, data);
                StartForegroundService(serviceIntent);
            }
            else
            {
                Toast.MakeText(this, "오디오 캡처 권한이 취소되었습니다.", ToastLength.Short)?.Show();
            }

            Finish();
        }
    }
}
