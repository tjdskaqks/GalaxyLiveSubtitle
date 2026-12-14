using Android;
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
using Android.Widget;
using GalaxyLiveSubtitle.Android.Activities;
using GalaxyLiveSubtitle.Android.Overlay;
using GalaxyLiveSubtitle.Android.Runtime;
using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Core.Inference;
using GalaxyLiveSubtitle.Core.Ui;

namespace GalaxyLiveSubtitle.Android.Services;

/// <summary>
/// On-device foreground service supporting both Android 10+ AudioPlaybackCapture (InternalMedia)
/// and low-latency Microphone live interpretation (VoiceRecognition) with automatic screen-off power saving.
/// Contains zero network or HTTP clients (100% offline inference path).
/// </summary>
[Service(
    Name = "com.galaxylivesubtitle.app.AudioCaptureForegroundService",
    Exported = false,
    ForegroundServiceType = ForegroundService.TypeMediaProjection | ForegroundService.TypeMicrophone)]
public sealed class AudioCaptureForegroundService : Service
{
    public const string ActionStart = "com.galaxylivesubtitle.app.action.START_CAPTURE";
    public const string ActionStartMicrophone = "com.galaxylivesubtitle.app.action.START_MICROPHONE";
    public const string ActionStop = "com.galaxylivesubtitle.app.action.STOP_CAPTURE";
    public const string ActionToggleDrag = "com.galaxylivesubtitle.app.action.TOGGLE_DRAG";
    public const string ActionToggleBubble = "com.galaxylivesubtitle.app.action.TOGGLE_BUBBLE";
    public const string ActionSwitchToMicrophone = "com.galaxylivesubtitle.app.action.SWITCH_TO_MIC";
    public const string ExtraResultCode = "com.galaxylivesubtitle.app.extra.RESULT_CODE";
    public const string ExtraResultData = "com.galaxylivesubtitle.app.extra.RESULT_DATA";

    private const string LogTag = "AudioCaptureService";
    private const string NotificationChannelId = "galaxy_live_subtitle_channel";
    private const int NotificationId = 4101;
    private const int MediaCaptureSampleRateHz = 48_000;
    private const int MediaCaptureChannels = 2;
    private const int MicPreferredSampleRateHz = 16_000;

    private SubtitleRuntimeHost? _runtimeHost;
    private OverlayWindowManager? _overlayManager;
    private MediaProjection? _mediaProjection;
    private ProjectionStopCallback? _projectionCallback;
    private AudioRecord? _audioRecord;
    private AudioCaptureChannelProducer? _audioProducer;
    private CancellationTokenSource? _sessionCts;
    private Task? _captureTask;
    private Task? _orchestratorTask;
    private ScreenPowerReceiver? _screenReceiver;
    private AudioSourceMode _activeAudioSource = AudioSourceMode.InternalMedia;
    private volatile bool _isScreenOffPaused;
    private volatile bool _hasMicFgsEligibility;
    private volatile bool _isAutoFallbackMicActive;
    private Handler? _mainHandler;

    public static Intent CreateStartIntent(Context context, int resultCode, Intent resultData)
    {
        var intent = new Intent(context, typeof(AudioCaptureForegroundService));
        intent.SetAction(ActionStart);
        intent.PutExtra(ExtraResultCode, resultCode);
        intent.PutExtra(ExtraResultData, resultData);
        return intent;
    }

    public static Intent CreateStartMicrophoneIntent(Context context)
    {
        var intent = new Intent(context, typeof(AudioCaptureForegroundService));
        intent.SetAction(ActionStartMicrophone);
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

    public static Intent CreateToggleBubbleIntent(Context context)
    {
        var intent = new Intent(context, typeof(AudioCaptureForegroundService));
        intent.SetAction(ActionToggleBubble);
        return intent;
    }

    public static Intent CreateSwitchToMicrophoneIntent(Context context)
    {
        var intent = new Intent(context, typeof(AudioCaptureForegroundService));
        intent.SetAction(ActionSwitchToMicrophone);
        return intent;
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration? newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        _overlayManager?.OnConfigurationChanged();
    }

    public override void OnCreate()
    {
        base.OnCreate();
        _mainHandler = new Handler(Looper.MainLooper!);
        _runtimeHost = SubtitleRuntimeHost.GetOrCreate(this);
        EnsureNotificationChannel();
        RegisterScreenPowerReceiver();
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
                UpdateForegroundNotification(updated);
            }

            return StartCommandResult.Sticky;
        }

        if (string.Equals(action, ActionToggleBubble, StringComparison.Ordinal))
        {
            if (_runtimeHost is not null)
            {
                var updated = _runtimeHost.ToggleMinimizedBubble();
                _overlayManager?.ApplyStyleSettings(updated);
                UpdateForegroundNotification(updated);
            }

            return StartCommandResult.Sticky;
        }

        if (string.Equals(action, ActionSwitchToMicrophone, StringComparison.Ordinal))
        {
            if (CheckSelfPermission(Manifest.Permission.RecordAudio) != Permission.Granted)
            {
                Toast.MakeText(this, "마이크 권한이 필요합니다. 앱 설정에서 오디오 권한을 허용해 주세요.", ToastLength.Long)?.Show();
                var settingsIntent = new Intent(this, typeof(SettingsActivity));
                settingsIntent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
                StartActivity(settingsIntent);
                return StartCommandResult.Sticky;
            }

            StartMicrophoneCaptureSession(isAutoFallback: false);
            return StartCommandResult.NotSticky;
        }

        if (string.Equals(action, ActionStartMicrophone, StringComparison.Ordinal))
        {
            StartMicrophoneCaptureSession(isAutoFallback: false);
            return StartCommandResult.NotSticky;
        }

        if (string.Equals(action, ActionStart, StringComparison.Ordinal) && intent is not null)
        {
            StartInternalMediaCaptureSession(intent);
            return StartCommandResult.NotSticky;
        }

        StopSelf();
        return StartCommandResult.NotSticky;
    }

    public override void OnDestroy()
    {
        UnregisterScreenPowerReceiver();
        CleanupSessionResources();
        base.OnDestroy();
    }

    private void StartInternalMediaCaptureSession(Intent intent)
    {
        var host = _runtimeHost ??= SubtitleRuntimeHost.GetOrCreate(this);
        CleanupSessionResources();
        _activeAudioSource = AudioSourceMode.InternalMedia;
        _isAutoFallbackMicActive = false;
        host.UpdateRuntimePreferences(p => p with { AudioSource = AudioSourceMode.InternalMedia }, persist: false);

        // If RECORD_AUDIO is already granted at foreground launch, register BOTH TypeMediaProjection | TypeMicrophone
        // so we can legally hot-fallback to speaker microphone capture if Samsung Secret Mode / Video Player / DRM
        // enforces ALLOW_CAPTURE_BY_NONE while the user is watching fullscreen video.
        var hasMicPermission = CheckSelfPermission(Manifest.Permission.RecordAudio) == Permission.Granted;
        _hasMicFgsEligibility = hasMicPermission;
        var fgsType = hasMicPermission && OperatingSystem.IsAndroidVersionAtLeast(30)
            ? ForegroundService.TypeMediaProjection | ForegroundService.TypeMicrophone
            : ForegroundService.TypeMediaProjection;
        StartForegroundWithMode(host.StyleSettings, fgsType);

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
                .SetSampleRate(MediaCaptureSampleRateHz)!
                .SetChannelMask(ChannelOut.Stereo)!
                .Build()!;

            var minBufferSize = AudioRecord.GetMinBufferSize(
                MediaCaptureSampleRateHz,
                ChannelIn.Stereo,
                Encoding.Pcm16bit);

            var frameBytesPer40Ms = MediaCaptureSampleRateHz * MediaCaptureChannels * sizeof(short) / 25;
            var bufferSizeBytes = Math.Max(Math.Max(minBufferSize, 4096) * 2, frameBytesPer40Ms);

            var audioRecord = new AudioRecord.Builder()
                .SetAudioFormat(audioFormat)!
                .SetBufferSizeInBytes(bufferSizeBytes)!
                .SetAudioPlaybackCaptureConfig(captureConfig)!
                .Build()!;

            StartPipelineWithAudioRecord(
                host,
                audioRecord,
                MediaCaptureSampleRateHz,
                MediaCaptureChannels,
                bufferSizeBytes);
        }
        catch (Exception ex)
        {
            Log.Error(LogTag, $"Failed to start AudioPlaybackCapture foreground service: {ex}");
            StopSessionAndSelf();
        }
    }

    private void StartMicrophoneCaptureSession(bool isAutoFallback)
    {
        var host = _runtimeHost ??= SubtitleRuntimeHost.GetOrCreate(this);
        CleanupSessionResources();
        _activeAudioSource = AudioSourceMode.Microphone;
        _isAutoFallbackMicActive = isAutoFallback;
        _hasMicFgsEligibility = true;
        host.UpdateRuntimePreferences(p => p with { AudioSource = AudioSourceMode.Microphone }, persist: false);

        // Android 14+ requires passing ONLY the single active ForegroundServiceType (TypeMicrophone).
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            StartForegroundWithMode(host.StyleSettings, ForegroundService.TypeMicrophone);
        }
        else
        {
            StartForeground(NotificationId, BuildNotification(host.StyleSettings));
        }

        try
        {
            var (audioRecord, sampleRateHz, channels, bufferSizeBytes) = CreateMicrophoneAudioRecord(preferSpeakerPlayback: true);
            StartPipelineWithAudioRecord(host, audioRecord, sampleRateHz, channels, bufferSizeBytes);
            if (isAutoFallback)
            {
                _overlayManager?.ShowTransientStatusBanner("🔒 비밀모드·보호 오디오 감지 → 스피커 마이크 자동 전환", 3800);
            }
            else if (host.RuntimePreferences.LanguageHint == SpokenLanguageHint.Ja)
            {
                _overlayManager?.ShowTransientStatusBanner("🔒 비밀모드·일본어 스피커 수음 시작 (팝업 없음)", 2600);
            }
        }
        catch (Exception ex)
        {
            Log.Error(LogTag, $"Failed to start Microphone foreground service: {ex}");
            StopSessionAndSelf();
        }
    }

    private static (AudioRecord Record, int SampleRateHz, int Channels, int BufferSizeBytes) CreateMicrophoneAudioRecord(bool preferSpeakerPlayback = false)
    {
        int[] candidateRates = [MicPreferredSampleRateHz, MediaCaptureSampleRateHz];
        AudioSource[] candidateSources = preferSpeakerPlayback
            ? [AudioSource.Mic, AudioSource.VoiceRecognition]
            : [AudioSource.VoiceRecognition, AudioSource.Mic];

        foreach (var source in candidateSources)
        {
            foreach (var rate in candidateRates)
            {
                var minBuffer = AudioRecord.GetMinBufferSize(rate, ChannelIn.Mono, Encoding.Pcm16bit);
                if (minBuffer <= 0)
                {
                    continue;
                }

                var frameBytesPer40Ms = rate * sizeof(short) / 25;
                var bufferSizeBytes = Math.Max(Math.Max(minBuffer, 2048) * 2, frameBytesPer40Ms);

                var audioFormat = new AudioFormat.Builder()
                    .SetEncoding(Encoding.Pcm16bit)!
                    .SetSampleRate(rate)!
                    .SetChannelMask((ChannelOut)(int)ChannelIn.Mono)!
                    .Build()!;

                var record = new AudioRecord.Builder()
                    .SetAudioSource(source)!
                    .SetAudioFormat(audioFormat)!
                    .SetBufferSizeInBytes(bufferSizeBytes)!
                    .Build()!;

                if (record.State == State.Initialized)
                {
                    return (record, rate, 1, bufferSizeBytes);
                }

                record.Release();
                record.Dispose();
            }
        }

        throw new InvalidOperationException("AudioRecord failed to initialize for Microphone capture.");
    }

    private void StartPipelineWithAudioRecord(
        SubtitleRuntimeHost host,
        AudioRecord audioRecord,
        int captureSampleRateHz,
        int captureChannels,
        int bufferSizeBytes)
    {
        _audioRecord = audioRecord;
        if (_audioRecord.State != State.Initialized)
        {
            throw new InvalidOperationException("AudioRecord is not initialized.");
        }

        host.Orchestrator.ResetSessionClock();

        _overlayManager = new OverlayWindowManager(
            this,
            host.PreferencesStore,
            host.StyleSettings,
            onStylePersisted: persisted =>
                host.UpdateStyleSettings(
                    s => s with
                    {
                        PositionPreset = persisted.PositionPreset,
                        OffsetX = persisted.OffsetX,
                        OffsetY = persisted.OffsetY,
                        LandscapeOffsetX = persisted.LandscapeOffsetX,
                        LandscapeOffsetY = persisted.LandscapeOffsetY,
                        HasCustomLandscapePosition = persisted.HasCustomLandscapePosition,
                        IsRollUpMode = persisted.IsRollUpMode,
                        IsMinimizedBubble = persisted.IsMinimizedBubble
                    },
                    persist: false));

        _overlayManager.Attach();
        host.AttachDisplaySink(_overlayManager);
        host.StyleSettingsChanged += OnStyleSettingsChanged;
        host.DrmSilenceMonitor.DrmSuspectedChanged += OnDrmSilenceChanged;

        var enableMicAutoGain = _activeAudioSource == AudioSourceMode.Microphone
                                && host.RuntimePreferences.MicrophoneSpeakerBoost;
        _audioProducer = host.CreateAudioCaptureProducer(captureSampleRateHz, captureChannels, enableMicAutoGain);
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

        _captureTask = Task.Run(
            () => RunAudioCaptureLoop(_audioRecord, _audioProducer, captureChannels, bufferSizeBytes, ct),
            ct);
    }

    private void StartForegroundWithMode(OverlayStyleSettings style, ForegroundService serviceType)
    {
        var notification = BuildNotification(style);
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            StartForeground(NotificationId, notification, serviceType);
        }
        else
        {
            StartForeground(NotificationId, notification);
        }
    }

    private void RunAudioCaptureLoop(
        AudioRecord audioRecord,
        AudioCaptureChannelProducer producer,
        int captureChannels,
        int bufferSizeBytes,
        CancellationToken ct)
    {
        var frameBytes = sizeof(short) * captureChannels;
        var readBuffer = new byte[Math.Max(frameBytes * 480, bufferSizeBytes / 2)];

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var bytesRead = audioRecord.Read(readBuffer, 0, readBuffer.Length);
                if (bytesRead > 0)
                {
                    if (_isScreenOffPaused)
                    {
                        continue;
                    }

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

    private void HandleScreenOff()
    {
        var host = _runtimeHost;
        if (host is null || !host.IsRunning || _isScreenOffPaused)
        {
            return;
        }

        _isScreenOffPaused = true;
        _ = Task.Run(async () =>
        {
            try
            {
                await host.Orchestrator.PauseAndDrainAsync().ConfigureAwait(false);
                Log.Info(LogTag, "Screen off detected: paused inference pipeline to conserve battery.");
            }
            catch (Exception ex) when (ex is not System.OperationCanceledException)
            {
                Log.Warn(LogTag, $"Failed to pause pipeline on screen off: {ex.Message}");
            }
        });
    }

    private void HandleScreenOn()
    {
        if (!_isScreenOffPaused)
        {
            return;
        }

        _isScreenOffPaused = false;
        _runtimeHost?.Orchestrator.Resume();
        Log.Info(LogTag, "Screen on detected: resumed inference pipeline.");
    }

    private void RegisterScreenPowerReceiver()
    {
        if (_screenReceiver is not null)
        {
            return;
        }

        _screenReceiver = new ScreenPowerReceiver(this);
        var filter = new IntentFilter();
        filter.AddAction(Intent.ActionScreenOff);
        filter.AddAction(Intent.ActionScreenOn);

        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            RegisterReceiver(_screenReceiver, filter, ReceiverFlags.NotExported);
        }
        else
        {
#pragma warning disable CA1422
            RegisterReceiver(_screenReceiver, filter);
#pragma warning restore CA1422
        }
    }

    private void UnregisterScreenPowerReceiver()
    {
        if (_screenReceiver is null)
        {
            return;
        }

        try
        {
            UnregisterReceiver(_screenReceiver);
        }
        catch (Java.Lang.IllegalArgumentException)
        {
            // Already unregistered.
        }
        finally
        {
            _screenReceiver.Dispose();
            _screenReceiver = null;
        }
    }

    private void OnStyleSettingsChanged(object? sender, OverlayStyleSettings updated)
    {
        _overlayManager?.ApplyStyleSettings(updated);
        UpdateForegroundNotification(updated);
    }

    private void OnDrmSilenceChanged(object? sender, bool isDrmSuspected)
    {
        var host = _runtimeHost;
        if (host is null)
        {
            return;
        }

        UpdateForegroundNotification(host.StyleSettings);
        if (!isDrmSuspected || _activeAudioSource != AudioSourceMode.InternalMedia)
        {
            return;
        }

        if (host.RuntimePreferences.AutoFallbackToMicrophone && _hasMicFgsEligibility)
        {
            Log.Info(LogTag, "Protected audio silence detected during active playback; hot-switching to speaker microphone capture.");
            _mainHandler?.Post(() =>
            {
                if (_activeAudioSource == AudioSourceMode.InternalMedia && host.IsRunning)
                {
                    StartMicrophoneCaptureSession(isAutoFallback: true);
                }
            });
            return;
        }

        _overlayManager?.ShowTransientStatusBanner(
            "🔒 비밀모드·보호 오디오 차단됨 · 상단 알림에서 '마이크 전환'을 눌러주세요",
            4500);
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
        if (_isScreenOffPaused)
        {
            _isScreenOffPaused = false;
            host?.Orchestrator.Resume();
        }

        if (host is not null)
        {
            host.StyleSettingsChanged -= OnStyleSettingsChanged;
            host.DrmSilenceMonitor.DrmSuspectedChanged -= OnDrmSilenceChanged;
            host.DrmSilenceMonitor.Reset();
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

    private Notification BuildNotification(OverlayStyleSettings style)
    {
        var toggleDragPendingIntent = PendingIntent.GetService(
            this,
            requestCode: 101,
            CreateToggleDragIntent(this),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;

        var toggleBubblePendingIntent = PendingIntent.GetService(
            this,
            requestCode: 103,
            CreateToggleBubbleIntent(this),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;

        var stopPendingIntent = PendingIntent.GetService(
            this,
            requestCode: 102,
            CreateStopIntent(this),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;

        var switchMicPendingIntent = PendingIntent.GetService(
            this,
            requestCode: 104,
            CreateSwitchToMicrophoneIntent(this),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;

        var dragActionLabel = style.IsDragEditMode ? "위치 고정" : "위치 이동";
        var bubbleActionLabel = style.IsMinimizedBubble ? "자막 복원" : "버블 축소";
        var switchMicAction = new Notification.Action.Builder((Icon?)null, "마이크 전환", switchMicPendingIntent).Build()!;
        var dragAction = new Notification.Action.Builder((Icon?)null, dragActionLabel, toggleDragPendingIntent).Build()!;
        var bubbleAction = new Notification.Action.Builder((Icon?)null, bubbleActionLabel, toggleBubblePendingIntent).Build()!;
        var stopAction = new Notification.Action.Builder((Icon?)null, "자막 중지", stopPendingIntent).Build()!;

        var isDrmBlocked = _runtimeHost?.DrmSilenceMonitor.IsDrmSuspected == true;
        var modeTag = _activeAudioSource == AudioSourceMode.Microphone
            ? (_isAutoFallbackMicActive ? "스피커 자동 수음" : "마이크 통역")
            : "내부 동영상";
        string contentText;
        if (isDrmBlocked)
        {
            contentText = "비밀모드·동영상앱·DRM 내부 오디오 차단됨 — '마이크 전환'을 탭하세요.";
        }
        else if (style.IsMinimizedBubble)
        {
            contentText = $"[{modeTag}] 최소화 버블 모드 — 화면의 '자막' 버튼을 탭해 복원";
        }
        else if (style.IsDragEditMode)
        {
            contentText = $"[{modeTag}] 위치 이동 모드 — 드래그 이동 · 더블탭 Roll-up 전환";
        }
        else
        {
            contentText = $"[{modeTag}] 100% 온디바이스 실시간 번역 자막 실행 중";
        }

        var builder = new Notification.Builder(this, NotificationChannelId)
            .SetContentTitle("Galaxy Live Subtitle")!
            .SetContentText(contentText)!
            .SetSmallIcon(Resource.Drawable.ic_subtitle_tile)!
            .SetOngoing(true)!;

        if (isDrmBlocked && _activeAudioSource == AudioSourceMode.InternalMedia)
        {
            builder.AddAction(switchMicAction);
            builder.AddAction(dragAction);
            builder.AddAction(stopAction);
        }
        else
        {
            builder.AddAction(dragAction);
            builder.AddAction(bubbleAction);
            builder.AddAction(stopAction);
        }

        return builder.Build()!;
    }

    private void UpdateForegroundNotification(OverlayStyleSettings style)
    {
        var notificationManager = GetSystemService(NotificationService) as NotificationManager;
        notificationManager?.Notify(NotificationId, BuildNotification(style));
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

    private sealed class ProjectionStopCallback : MediaProjection.Callback
    {
        private readonly WeakReference<AudioCaptureForegroundService>? _ownerRef;

        public ProjectionStopCallback(AudioCaptureForegroundService owner)
            : base()
        {
            _ownerRef = new WeakReference<AudioCaptureForegroundService>(owner);
        }

        public ProjectionStopCallback()
            : base()
        {
        }

        public ProjectionStopCallback(IntPtr javaReference, JniHandleOwnership transfer)
            : base(javaReference, transfer)
        {
        }

        public override void OnStop()
        {
            base.OnStop();
            if (_ownerRef?.TryGetTarget(out var owner) == true)
            {
                owner.StopSessionAndSelf();
            }
        }
    }

    private sealed class ScreenPowerReceiver : BroadcastReceiver
    {
        private readonly WeakReference<AudioCaptureForegroundService>? _ownerRef;

        public ScreenPowerReceiver(AudioCaptureForegroundService owner)
            : base()
        {
            _ownerRef = new WeakReference<AudioCaptureForegroundService>(owner);
        }

        public ScreenPowerReceiver()
            : base()
        {
        }

        public ScreenPowerReceiver(IntPtr javaReference, JniHandleOwnership transfer)
            : base(javaReference, transfer)
        {
        }

        public override void OnReceive(Context? context, Intent? intent)
        {
            if (_ownerRef is null || !_ownerRef.TryGetTarget(out var owner))
            {
                return;
            }

            var action = intent?.Action;
            if (string.Equals(action, Intent.ActionScreenOff, StringComparison.Ordinal))
            {
                owner.HandleScreenOff();
            }
            else if (string.Equals(action, Intent.ActionScreenOn, StringComparison.Ordinal))
            {
                owner.HandleScreenOn();
            }
        }
    }
}
