using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.Media;
using Android.Media.Projection;
using Android.OS;
using Android.Runtime;
using Android.Service.QuickSettings;
using Android.Util;
using GalaxyLiveSubtitle.Android.Overlay;
using GalaxyLiveSubtitle.Android.Runtime;
using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Core.Ui;

namespace GalaxyLiveSubtitle.Android.Services;

/// <summary>
/// On-device foreground service capturing internal media audio via Android 10+ AudioPlaybackCapture
/// and streaming frames directly to <see cref="SubtitleRuntimeHost.Orchestrator"/> and <see cref="OverlayWindowManager"/>.
/// Contains zero network or HTTP clients (100% offline inference path).
/// </summary>
[Service(
    Name = "com.galaxylivesubtitle.app.AudioCaptureForegroundService",
    Exported = false,
    ForegroundServiceType = ForegroundService.TypeMediaProjection)]
public sealed class AudioCaptureForegroundService : Service
{
    public const string ActionStart = "com.galaxylivesubtitle.app.action.START_CAPTURE";
    public const string ActionStop = "com.galaxylivesubtitle.app.action.STOP_CAPTURE";
    public const string ActionToggleDrag = "com.galaxylivesubtitle.app.action.TOGGLE_DRAG";
    public const string ExtraResultCode = "com.galaxylivesubtitle.app.extra.RESULT_CODE";
    public const string ExtraResultData = "com.galaxylivesubtitle.app.extra.RESULT_DATA";

    private const string LogTag = "AudioCaptureService";
    private const string NotificationChannelId = "galaxy_live_subtitle_channel";
    private const int NotificationId = 4101;
    private const int CaptureSampleRateHz = 48_000;
    private const int CaptureChannels = 2;

    private SubtitleRuntimeHost? _runtimeHost;
    private OverlayWindowManager? _overlayManager;
    private MediaProjection? _mediaProjection;
    private ProjectionStopCallback? _projectionCallback;
    private AudioRecord? _audioRecord;
    private AudioCaptureChannelProducer? _audioProducer;
    private CancellationTokenSource? _sessionCts;
    private Task? _captureTask;
    private Task? _orchestratorTask;

    public static Intent CreateStartIntent(Context context, int resultCode, Intent resultData)
    {
        var intent = new Intent(context, typeof(AudioCaptureForegroundService));
        intent.SetAction(ActionStart);
        intent.PutExtra(ExtraResultCode, resultCode);
        intent.PutExtra(ExtraResultData, resultData);
        return intent;
    }

    public static Intent CreateStopIntent(Context context)
    {
        var intent = new Intent(context, typeof(AudioCaptureForegroundService));
        intent.SetAction(ActionStop);
        return intent;
    }

    public static Intent CreateToggleDragIntent(Context context)
    {
        var intent = new Intent(context, typeof(AudioCaptureForegroundService));
        intent.SetAction(ActionToggleDrag);
        return intent;
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        _runtimeHost = SubtitleRuntimeHost.GetOrCreate(this);
        EnsureNotificationChannel();
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        var action = intent?.Action;
        if (string.Equals(action, ActionStop, StringComparison.Ordinal))
        {
            StopSessionAndSelf();
            return StartCommandResult.NotSticky;
        }

        if (string.Equals(action, ActionToggleDrag, StringComparison.Ordinal))
        {
            if (_runtimeHost is not null)
            {
                var updated = _runtimeHost.ToggleDragEditMode();
                _overlayManager?.SetDragEditMode(updated.IsDragEditMode);
                UpdateForegroundNotification(updated.IsDragEditMode);
            }

            return StartCommandResult.Sticky;
        }

        if (string.Equals(action, ActionStart, StringComparison.Ordinal) && intent is not null)
        {
            StartCaptureSession(intent);
            return StartCommandResult.NotSticky;
        }

        StopSelf();
        return StartCommandResult.NotSticky;
    }

    public override void OnDestroy()
    {
        CleanupSessionResources();
        base.OnDestroy();
    }

    private void StartCaptureSession(Intent intent)
    {
        var host = _runtimeHost ??= SubtitleRuntimeHost.GetOrCreate(this);
        CleanupSessionResources();

        // Android 10+/14+/15 requires calling StartForeground(TypeMediaProjection) BEFORE GetMediaProjection.
        var notification = BuildNotification(host.IsDragModeEnabled);
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            StartForeground(NotificationId, notification, ForegroundService.TypeMediaProjection);
        }
        else
        {
            StartForeground(NotificationId, notification);
        }

        var resultCode = intent.GetIntExtra(ExtraResultCode, (int)Result.Canceled);
        var resultData = ExtractResultDataIntent(intent);
        if (resultCode != (int)Result.Ok || resultData is null)
        {
            Log.Warn(LogTag, "Missing valid MediaProjection consent result; stopping service.");
            StopSessionAndSelf();
            return;
        }

        try
        {
            var projectionManager = GetSystemService(MediaProjectionService).JavaCast<MediaProjectionManager>()
                ?? throw new InvalidOperationException("MediaProjectionManager is unavailable.");

            _mediaProjection = projectionManager.GetMediaProjection(resultCode, resultData)
                ?? throw new InvalidOperationException("MediaProjectionManager returned null projection.");

            _projectionCallback = new ProjectionStopCallback(this);
            _mediaProjection.RegisterCallback(_projectionCallback, new Handler(Looper.MainLooper!));

            var captureConfig = new AudioPlaybackCaptureConfiguration.Builder(_mediaProjection)
                .AddMatchingUsage(AudioUsageKind.Media)!
                .AddMatchingUsage(AudioUsageKind.Game)!
                .AddMatchingUsage(AudioUsageKind.Unknown)!
                .Build()!;

            var audioFormat = new AudioFormat.Builder()
                .SetEncoding(Encoding.Pcm16bit)!
                .SetSampleRate(CaptureSampleRateHz)!
                .SetChannelMask(ChannelOut.Stereo)!
                .Build()!;

            var minBufferSize = AudioRecord.GetMinBufferSize(
                CaptureSampleRateHz,
                ChannelIn.Stereo,
                Encoding.Pcm16bit);

            var frameBytesPer40Ms = CaptureSampleRateHz * CaptureChannels * sizeof(short) / 25;
            var bufferSizeBytes = Math.Max(Math.Max(minBufferSize, 4096) * 2, frameBytesPer40Ms);

            _audioRecord = new AudioRecord.Builder()
                .SetAudioFormat(audioFormat)!
                .SetBufferSizeInBytes(bufferSizeBytes)!
                .SetAudioPlaybackCaptureConfig(captureConfig)!
                .Build()!;

            if (_audioRecord.State != State.Initialized)
            {
                throw new InvalidOperationException("AudioRecord failed to initialize for AudioPlaybackCapture.");
            }

            _overlayManager = new OverlayWindowManager(
                this,
                host.PreferencesStore,
                host.StyleSettings,
                onPositionPersisted: persisted =>
                    host.UpdateStyleSettings(
                        s => s with { OffsetX = persisted.OffsetX, OffsetY = persisted.OffsetY },
                        persist: false));

            _overlayManager.Attach();
            host.AttachDisplaySink(_overlayManager);
            host.StyleSettingsChanged += OnStyleSettingsChanged;

            _audioProducer = host.CreateAudioCaptureProducer(CaptureSampleRateHz, CaptureChannels);
            _sessionCts = new CancellationTokenSource();
            var ct = _sessionCts.Token;

            _audioRecord.StartRecording();
            host.SetRunningState(true);
            RequestQuickTileSync();

            _ = Task.Run(async () =>
            {
                try
                {
                    await host.TryAutoActivateInstalledModelsAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not System.OperationCanceledException)
                {
                    Log.Warn(LogTag, $"Auto-activation error: {ex.Message}");
                }
            }, ct);

            _orchestratorTask = Task.Run(async () =>
            {
                try
                {
                    await host.Orchestrator.RunAsync(_audioProducer.Reader, ct).ConfigureAwait(false);
                }
                catch (System.OperationCanceledException)
                {
                    // Normal shutdown.
                }
                catch (Exception ex)
                {
                    Log.Error(LogTag, $"SubtitleOrchestrator loop faulted: {ex}");
                }
            }, ct);

            _captureTask = Task.Run(() => RunAudioCaptureLoop(_audioRecord, _audioProducer, bufferSizeBytes, ct), ct);
        }
        catch (Exception ex)
        {
            Log.Error(LogTag, $"Failed to start AudioPlaybackCapture foreground service: {ex}");
            StopSessionAndSelf();
        }
    }

    private static void RunAudioCaptureLoop(
        AudioRecord audioRecord,
        AudioCaptureChannelProducer producer,
        int bufferSizeBytes,
        CancellationToken ct)
    {
        const int frameBytes = sizeof(short) * CaptureChannels;
        var readBuffer = new byte[Math.Max(frameBytes * 480, bufferSizeBytes / 2)];

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var bytesRead = audioRecord.Read(readBuffer, 0, readBuffer.Length);
                if (bytesRead > 0)
                {
                    var alignedBytes = bytesRead - (bytesRead % frameBytes);
                    if (alignedBytes > 0)
                    {
                        producer.PublishPcm16Frame(
                            readBuffer.AsSpan(0, alignedBytes),
                            SystemClock.ElapsedRealtime());
                    }
                }
                else if (bytesRead < 0)
                {
                    Log.Warn(LogTag, $"AudioRecord.Read returned error code {bytesRead}; ending capture loop.");
                    break;
                }
            }
        }
        catch (System.OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            Log.Error(LogTag, $"Audio capture loop faulted: {ex}");
        }
        finally
        {
            producer.Complete();
        }
    }

    private void OnStyleSettingsChanged(object? sender, OverlayStyleSettings updated)
    {
        _overlayManager?.ApplyStyleSettings(updated);
        UpdateForegroundNotification(updated.IsDragEditMode);
    }

    private void StopSessionAndSelf()
    {
        CleanupSessionResources();
        StopForeground(StopForegroundFlags.Remove);
        StopSelf();
    }

    private void CleanupSessionResources()
    {
        var host = _runtimeHost;
        if (host is not null)
        {
            host.StyleSettingsChanged -= OnStyleSettingsChanged;
            if (_overlayManager is not null)
            {
                host.DetachDisplaySink(_overlayManager);
            }
        }

        if (_sessionCts is not null)
        {
            try
            {
                _sessionCts.Cancel();
            }
            catch
            {
                // Ignore cancellation exceptions on shutdown.
            }
        }

        if (_audioRecord is not null)
        {
            try
            {
                if (_audioRecord.RecordingState == RecordState.Recording)
                {
                    _audioRecord.Stop();
                }
            }
            catch
            {
                // Ignore AudioRecord stop errors during teardown.
            }
            finally
            {
                _audioRecord.Release();
                _audioRecord.Dispose();
                _audioRecord = null;
            }
        }

        if (_audioProducer is not null)
        {
            _audioProducer.Complete();
            _audioProducer.Dispose();
            _audioProducer = null;
        }

        if (_mediaProjection is not null)
        {
            try
            {
                if (_projectionCallback is not null)
                {
                    _mediaProjection.UnregisterCallback(_projectionCallback);
                }

                _mediaProjection.Stop();
            }
            catch
            {
                // Ignore projection stop errors during teardown.
            }
            finally
            {
                _mediaProjection.Dispose();
                _mediaProjection = null;
                _projectionCallback?.Dispose();
                _projectionCallback = null;
            }
        }

        if (_overlayManager is not null)
        {
            _overlayManager.Detach();
            _overlayManager.Dispose();
            _overlayManager = null;
        }

        _sessionCts?.Dispose();
        _sessionCts = null;
        _captureTask = null;
        _orchestratorTask = null;

        if (host is not null)
        {
            host.SetDragEditMode(false);
            host.SetRunningState(false);
        }

        RequestQuickTileSync();
    }

    private void EnsureNotificationChannel()
    {
        var notificationManager = GetSystemService(NotificationService) as NotificationManager;
        if (notificationManager is null)
        {
            return;
        }

        var channel = new NotificationChannel(
            NotificationChannelId,
            "실시간 번역 자막",
            NotificationImportance.Low)
        {
            Description = "온디바이스 실시간 음성 번역 자막 오버레이 제어"
        };
        channel.SetSound(null, null);
        channel.EnableVibration(false);
        notificationManager.CreateNotificationChannel(channel);
    }

    private Notification BuildNotification(bool isDragModeEnabled)
    {
        var toggleDragPendingIntent = PendingIntent.GetService(
            this,
            requestCode: 101,
            CreateToggleDragIntent(this),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;

        var stopPendingIntent = PendingIntent.GetService(
            this,
            requestCode: 102,
            CreateStopIntent(this),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;

        var dragActionLabel = isDragModeEnabled ? "위치 고정" : "위치 이동";
        var dragAction = new Notification.Action.Builder((Icon?)null, dragActionLabel, toggleDragPendingIntent).Build()!;
        var stopAction = new Notification.Action.Builder((Icon?)null, "자막 중지", stopPendingIntent).Build()!;

        var contentText = isDragModeEnabled
            ? "자막 위치 이동 모드 활성화됨 — 드래그 후 고정하세요."
            : "100% 온디바이스 실시간 번역 자막 실행 중";

        return new Notification.Builder(this, NotificationChannelId)
            .SetContentTitle("Galaxy Live Subtitle")!
            .SetContentText(contentText)!
            .SetSmallIcon(global::Android.Resource.Drawable.IcMediaPlay)!
            .SetOngoing(true)!
            .AddAction(dragAction)!
            .AddAction(stopAction)!
            .Build()!;
    }

    private void UpdateForegroundNotification(bool isDragModeEnabled)
    {
        var notificationManager = GetSystemService(NotificationService) as NotificationManager;
        notificationManager?.Notify(NotificationId, BuildNotification(isDragModeEnabled));
    }

    private void RequestQuickTileSync()
    {
        try
        {
            var componentName = new ComponentName(this, Java.Lang.Class.FromType(typeof(SubtitleTileService)));
            TileService.RequestListeningState(this, componentName);
        }
        catch
        {
            // Tile may not be pinned by the user yet.
        }
    }

    private static Intent? ExtractResultDataIntent(Intent intent)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            return intent.GetParcelableExtra(ExtraResultData, Java.Lang.Class.FromType(typeof(Intent))) as Intent;
        }

#pragma warning disable CA1422
        return intent.GetParcelableExtra(ExtraResultData) as Intent;
#pragma warning restore CA1422
    }

    private sealed class ProjectionStopCallback(AudioCaptureForegroundService owner) : MediaProjection.Callback
    {
        public override void OnStop()
        {
            base.OnStop();
            owner.StopSessionAndSelf();
        }
    }
}
