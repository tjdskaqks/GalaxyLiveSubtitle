using Android.Content;
using Android.Runtime;
using Android.Util;
using GalaxyLiveSubtitle.Android.Platform;
using GalaxyLiveSubtitle.Core;
using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Core.Engines;
using GalaxyLiveSubtitle.Core.Inference;
using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Services;
using GalaxyLiveSubtitle.Core.Transcript;
using GalaxyLiveSubtitle.Core.Ui;

namespace GalaxyLiveSubtitle.Android.Runtime;

/// <summary>
/// Thread-safe process-wide runtime host wiring on-device inference, model management, and overlay state.
/// Network access is strictly confined to <see cref="ModelManager"/> (catalog/download in SettingsActivity);
/// <see cref="Orchestrator"/> and audio capture services hold zero HTTP/network references.
/// </summary>
public sealed class SubtitleRuntimeHost
{
    private const string LogTag = "SubtitleRuntimeHost";

    private static readonly Lock SingletonLock = new();
    private static SubtitleRuntimeHost? _instance;
    private static int _crashLoggerRegistered;

    private readonly Lock _stateLock = new();
    private readonly SemaphoreSlim _autoActivateLock = new(1, 1);
    private readonly HttpClient _settingsCatalogHttpClient;
    private readonly BroadcastSubtitleSink _broadcastSink;

    private OverlayStyleSettings _styleSettings;
    private SubtitleRuntimePreferences _runtimePreferences;
    private SubtitleState? _currentSubtitle;
    private ModelsManifest? _cachedManifest;
    private IReadOnlyList<InstalledModelRecord> _cachedInstalledModels = [];
    private volatile bool _isRunning;
    private volatile bool _hasRequiredModelsInstalled;

    private SubtitleRuntimeHost(Context applicationContext)
    {
        var filesDir = applicationContext.FilesDir?.AbsolutePath
            ?? throw new InvalidOperationException("Android FilesDir is unavailable.");

        ModelsRootDirectory = Path.Combine(filesDir, "models");
        Directory.CreateDirectory(ModelsRootDirectory);
        RegisterCrashDiagnosticsOnce(filesDir);

        PreferencesStore = new OverlayPreferencesStore(applicationContext);
        DiskSpaceProbe = new AndroidDiskSpaceProbe(applicationContext);
        SafStreamSource = new AndroidSafStreamSource(applicationContext);
        EngineFactory = new DefaultEngineFactory();

        _styleSettings = PreferencesStore.LoadStyleSettings();
        _runtimePreferences = PreferencesStore.LoadRuntimePreferences();
        HistoryStore = new SubtitleHistoryStore();
        global::Android.Media.AudioManager? audioManager = null;
        try
        {
            var rawAudioService = applicationContext.GetSystemService(Context.AudioService);
            audioManager = rawAudioService as global::Android.Media.AudioManager
                ?? (rawAudioService is not null ? rawAudioService.JavaCast<global::Android.Media.AudioManager>() : null);
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"AudioManager lookup skipped: {ex.Message}");
        }

        DrmSilenceMonitor = new DrmSilenceMonitor(
            isSystemMediaPlayingProvider: audioManager is not null ? () => audioManager.IsMusicActive : null);
        _broadcastSink = new BroadcastSubtitleSink(OnBroadcastSubtitleChanged);

        // Inference orchestrator is 100% on-device with zero network/HttpClient references.
        Orchestrator = new SubtitleOrchestrator(
            sink: _broadcastSink,
            promptTemplateProvider: ResolveActivePromptTemplate,
            historyStore: HistoryStore,
            drmSilenceMonitor: DrmSilenceMonitor);
        Orchestrator.UpdateRuntimeSettings(_styleSettings.DisplayMode, _runtimePreferences);

        _settingsCatalogHttpClient = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        _settingsCatalogHttpClient.DefaultRequestHeaders.UserAgent.ParseAdd("GalaxyLiveSubtitle/1.7.0");

        ModelManager = new ModelManagerService(
            modelsRootDirectory: ModelsRootDirectory,
            httpClient: _settingsCatalogHttpClient,
            diskSpaceProbe: DiskSpaceProbe,
            safStreamSource: SafStreamSource,
            engineFactory: EngineFactory,
            pipelineGate: Orchestrator,
            embeddedManifestProvider: DefaultManifestResource.ReadJson);

        Orchestrator.AttachCoordinator(ModelManager.HotSwap, ResolveActivePromptTemplate);
    }

    public static SubtitleRuntimeHost GetOrCreate(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var existing = Volatile.Read(ref _instance);
        if (existing is not null)
        {
            return existing;
        }

        lock (SingletonLock)
        {
            if (_instance is null)
            {
                var appContext = context.ApplicationContext ?? context;
                _instance = new SubtitleRuntimeHost(appContext);
            }

            return _instance;
        }
    }

    public string ModelsRootDirectory { get; }
    public OverlayPreferencesStore PreferencesStore { get; }
    public IDiskSpaceProbe DiskSpaceProbe { get; }
    public ISafStreamSource SafStreamSource { get; }
    public DefaultEngineFactory EngineFactory { get; }
    public SubtitleOrchestrator Orchestrator { get; }
    public SubtitleHistoryStore HistoryStore { get; }
    public DrmSilenceMonitor DrmSilenceMonitor { get; }
    public ModelManagerService ModelManager { get; }
    public EngineHotSwapCoordinator HotSwap => ModelManager.HotSwap;

    public bool IsRunning => _isRunning;

    public bool HasRequiredModelsInstalled => _hasRequiredModelsInstalled;

    public OverlayStyleSettings StyleSettings
    {
        get
        {
            lock (_stateLock)
            {
                return _styleSettings;
            }
        }
    }

    public bool IsDragModeEnabled => StyleSettings.IsDragEditMode;

    public SubtitleRuntimePreferences RuntimePreferences
    {
        get
        {
            lock (_stateLock)
            {
                return _runtimePreferences;
            }
        }
    }

    public SubtitleState? CurrentSubtitle
    {
        get
        {
            lock (_stateLock)
            {
                return _currentSubtitle;
            }
        }
    }

    public ActiveModelSelection ActiveSelection => new(
        ActiveVadModelId: HotSwap.ActiveVadModelId,
        ActiveSttModelId: HotSwap.ActiveSttModelId,
        ActiveTranslationModelId: HotSwap.ActiveTranslationModelId);

    public event EventHandler<bool>? RuntimeStateChanged;
    public event EventHandler<OverlayStyleSettings>? StyleSettingsChanged;
    public event EventHandler<SubtitleRuntimePreferences>? RuntimePreferencesChanged;
    public event EventHandler<SubtitleState>? SubtitleUpdated;

    public AudioCaptureChannelProducer CreateAudioCaptureProducer(
        int sampleRateHz = 48_000,
        int channels = 2,
        bool enableMicrophoneAutoGain = false)
    {
        var format = new AudioCaptureFormat(
            SampleRateHz: sampleRateHz,
            Channels: channels,
            TargetSampleRateHz: 16_000);
        return new AudioCaptureChannelProducer(
            format,
            microphoneAutoGain: enableMicrophoneAutoGain ? new MicrophoneAutoGain() : null);
    }

    public void AttachDisplaySink(ISubtitleDisplaySink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        _broadcastSink.Attach(sink);
    }

    public void DetachDisplaySink(ISubtitleDisplaySink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        _broadcastSink.Detach(sink);
    }

    public void SetRunningState(bool isRunning)
    {
        var changed = false;
        lock (_stateLock)
        {
            if (_isRunning != isRunning)
            {
                _isRunning = isRunning;
                changed = true;
            }
        }

        if (changed)
        {
            RuntimeStateChanged?.Invoke(this, isRunning);
        }
    }

    public OverlayStyleSettings UpdateStyleSettings(
        Func<OverlayStyleSettings, OverlayStyleSettings> updater,
        bool persist = true)
    {
        ArgumentNullException.ThrowIfNull(updater);

        OverlayStyleSettings updated;
        SubtitleRuntimePreferences currentRuntime;
        lock (_stateLock)
        {
            updated = updater(_styleSettings);
            _styleSettings = updated;
            currentRuntime = _runtimePreferences;
        }

        if (persist)
        {
            PreferencesStore.SaveStyleSettings(updated);
        }

        Orchestrator.UpdateRuntimeSettings(updated.DisplayMode, currentRuntime);
        StyleSettingsChanged?.Invoke(this, updated);
        return updated;
    }

    public SubtitleRuntimePreferences UpdateRuntimePreferences(
        Func<SubtitleRuntimePreferences, SubtitleRuntimePreferences> updater,
        bool persist = true)
    {
        ArgumentNullException.ThrowIfNull(updater);

        SubtitleRuntimePreferences updated;
        OverlayStyleSettings currentStyle;
        lock (_stateLock)
        {
            updated = updater(_runtimePreferences);
            _runtimePreferences = updated;
            currentStyle = _styleSettings;
        }

        if (persist)
        {
            PreferencesStore.SaveRuntimePreferences(updated);
        }

        Orchestrator.UpdateRuntimeSettings(currentStyle.DisplayMode, updated);
        RuntimePreferencesChanged?.Invoke(this, updated);
        return updated;
    }

    public OverlayStyleSettings SetDragEditMode(bool enabled)
        => UpdateStyleSettings(s => s with { IsDragEditMode = enabled }, persist: false);

    public OverlayStyleSettings ToggleDragEditMode()
        => UpdateStyleSettings(s => s with { IsDragEditMode = !s.IsDragEditMode }, persist: false);

    public OverlayStyleSettings ToggleMinimizedBubble()
        => UpdateStyleSettings(s => s with { IsMinimizedBubble = !s.IsMinimizedBubble }, persist: true);

    public OverlayStyleSettings ToggleRollUpMode()
        => UpdateStyleSettings(s => s with { IsRollUpMode = !s.IsRollUpMode }, persist: true);

    public async Task<ModelsManifest> LoadCatalogAsync(CancellationToken ct = default)
    {
        var manifest = await ModelManager.LoadCatalogAsync(ct).ConfigureAwait(false);
        lock (_stateLock)
        {
            _cachedManifest = manifest;
        }

        return manifest;
    }

    public async Task<ModelsManifest> RefreshCatalogAsync(Uri? overrideUrl = null, CancellationToken ct = default)
    {
        var manifest = await ModelManager.RefreshCatalogAsync(overrideUrl, ct).ConfigureAwait(false);
        lock (_stateLock)
        {
            _cachedManifest = manifest;
        }

        return manifest;
    }

    public async Task<IReadOnlyList<InstalledModelRecord>> RefreshInstalledModelsSnapshotAsync(CancellationToken ct = default)
    {
        var installed = await ModelManager.GetInstalledModelsAsync(ct).ConfigureAwait(false);
        lock (_stateLock)
        {
            _cachedInstalledModels = installed;
            _hasRequiredModelsInstalled = ModelCatalogPresenter.HasRequiredModelsInstalled(installed);
        }

        return installed;
    }

    public async Task ActivateAndPersistModelAsync(
        InstalledModelRecord installedModel,
        ModelDescriptor descriptor,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(installedModel);
        ArgumentNullException.ThrowIfNull(descriptor);

        await ModelManager.ActivateModelAsync(installedModel, descriptor, ct).ConfigureAwait(false);
        PreferencesStore.SaveActiveModelId(installedModel.Category, installedModel.ModelId);

        if (HotSwap.ActiveTranslationEngine is LlamaSharpTranslationEngine llamaEngine)
        {
            var profile = PerformancePresetProfile.Resolve(RuntimePreferences.Preset);
            llamaEngine.SetMaxTokens(profile.MaxTokens);
            ScheduleBackgroundPrefixPrewarm(llamaEngine, descriptor.PromptTemplate);
        }
    }

    private void ScheduleBackgroundPrefixPrewarm(LlamaSharpTranslationEngine llamaEngine, string? promptTemplate)
    {
        var template = string.IsNullOrWhiteSpace(promptTemplate)
            ? SlidingWindowTranslationContext.DefaultPromptTemplate
            : promptTemplate;
        var sampleLang = RuntimePreferences.LanguageHint switch
        {
            SpokenLanguageHint.En => DetectedLanguage.En,
            SpokenLanguageHint.Zh => DetectedLanguage.Zh,
            _ => DetectedLanguage.Ja
        };
        var dummyContext = new SlidingWindowTranslationContext(maxSentences: 1);
        var samplePrompt = dummyContext.BuildPrompt(template, sampleLang, "warmup");
        var (systemPrefix, _) = LlamaPromptSplitter.SplitSystemPrefixAndUserTurn(samplePrompt);
        if (string.IsNullOrEmpty(systemPrefix))
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await llamaEngine.PrewarmSystemPrefixAsync(systemPrefix).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is ObjectDisposedException or OperationCanceledException)
            {
                // Ignored if model was swapped or disposed during prewarm.
            }
            catch (Exception ex)
            {
                Log.Warn(LogTag, $"Background KV prefix prewarm skipped: {ex.Message}");
            }
        });
    }

    public async Task<bool> DeleteInstalledModelAsync(
        InstalledModelRecord record,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        var isActive = HotSwap.IsModelActive(record.ModelId);
        if (isActive && IsRunning)
        {
            throw new InvalidOperationException("실시간 자막 실행 중에는 활성 모델을 삭제할 수 없습니다. 자막을 중지한 뒤 삭제해 주세요.");
        }

        bool deleted;
        if (isActive)
        {
            deleted = await ModelManager
                .UnloadAndDeleteModelVersionAsync(record.ModelId, record.Version, record.Category, ct)
                .ConfigureAwait(false);
            PreferencesStore.SaveActiveModelId(record.Category, null);
        }
        else
        {
            deleted = await ModelManager
                .DeleteModelVersionAsync(record.ModelId, record.Version, ct)
                .ConfigureAwait(false);
        }

        await RefreshInstalledModelsSnapshotAsync(ct).ConfigureAwait(false);
        return deleted;
    }

    public async Task TryAutoActivateInstalledModelsAsync(CancellationToken ct = default)
    {
        await _autoActivateLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var manifest = await LoadCatalogAsync(ct).ConfigureAwait(false);
            var installed = await RefreshInstalledModelsSnapshotAsync(ct).ConfigureAwait(false);
            if (installed.Count == 0)
            {
                return;
            }

            var savedSelection = PreferencesStore.LoadActiveModelSelection();

            if (HotSwap.ActiveVadEngine is null)
            {
                await TryActivateCategoryAsync(ModelCategory.Vad, savedSelection.ActiveVadModelId, manifest, installed, ct)
                    .ConfigureAwait(false);
            }

            if (HotSwap.ActiveSttEngine is null)
            {
                await TryActivateCategoryAsync(ModelCategory.Stt, savedSelection.ActiveSttModelId, manifest, installed, ct)
                    .ConfigureAwait(false);
            }

            if (HotSwap.ActiveTranslationEngine is null)
            {
                await TryActivateCategoryAsync(ModelCategory.Mt, savedSelection.ActiveTranslationModelId, manifest, installed, ct)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            _autoActivateLock.Release();
        }
    }

    private async Task TryActivateCategoryAsync(
        ModelCategory category,
        string? preferredModelId,
        ModelsManifest manifest,
        IReadOnlyList<InstalledModelRecord> installed,
        CancellationToken ct)
    {
        var candidates = installed
            .Where(m => m.Category.IsValidForRole(category))
            .OrderByDescending(static m => m.InstalledAtUtc)
            .ToList();

        if (candidates.Count == 0)
        {
            return;
        }

        var chosen = !string.IsNullOrWhiteSpace(preferredModelId)
            ? candidates.FirstOrDefault(m => string.Equals(m.ModelId, preferredModelId, StringComparison.OrdinalIgnoreCase)) ?? candidates[0]
            : candidates[0];

        var descriptor = manifest.Models.FirstOrDefault(d =>
            string.Equals(d.Id, chosen.ModelId, StringComparison.OrdinalIgnoreCase));
        if (descriptor is null)
        {
            return;
        }

        try
        {
            await ActivateAndPersistModelAsync(chosen, descriptor, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn(LogTag, $"Auto-activation skipped for {category} model '{chosen.ModelId}': {ex.Message}");
        }
    }

    private string? ResolveActivePromptTemplate()
    {
        var activeMtId = HotSwap.ActiveTranslationModelId;
        if (string.IsNullOrWhiteSpace(activeMtId))
        {
            return null;
        }

        ModelsManifest? manifest;
        lock (_stateLock)
        {
            manifest = _cachedManifest;
        }

        return manifest?.Models
            .FirstOrDefault(m => string.Equals(m.Id, activeMtId, StringComparison.OrdinalIgnoreCase))
            ?.PromptTemplate;
    }

    private static void RegisterCrashDiagnosticsOnce(string filesDir)
    {
        if (Interlocked.Exchange(ref _crashLoggerRegistered, 1) != 0)
        {
            return;
        }

        var crashLogPath = Path.Combine(filesDir, "last_crash.log");

        void PersistCrash(string source, Exception? ex)
        {
            try
            {
                var summary = $"[{DateTimeOffset.UtcNow:O}] [{source}]\n{ex}\n";
                Log.Error(LogTag, summary);
                File.WriteAllText(crashLogPath, summary);
            }
            catch
            {
                // Best-effort diagnostics only; never throw during unhandled exception handling.
            }
        }

        AndroidEnvironment.UnhandledExceptionRaiser += (_, e) => PersistCrash("AndroidEnvironment", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => PersistCrash("AppDomain", e.ExceptionObject as Exception);
    }

    private void OnBroadcastSubtitleChanged(SubtitleState state)
    {
        lock (_stateLock)
        {
            _currentSubtitle = state;
        }

        SubtitleUpdated?.Invoke(this, state);
    }

    private sealed class BroadcastSubtitleSink(Action<SubtitleState> onUpdate) : ISubtitleDisplaySink
    {
        private readonly Lock _sinksLock = new();
        private readonly List<ISubtitleDisplaySink> _sinks = [];

        public void Attach(ISubtitleDisplaySink sink)
        {
            lock (_sinksLock)
            {
                if (!_sinks.Contains(sink))
                {
                    _sinks.Add(sink);
                }
            }
        }

        public void Detach(ISubtitleDisplaySink sink)
        {
            lock (_sinksLock)
            {
                _sinks.Remove(sink);
            }
        }

        public void OnSubtitleChanged(SubtitleState state)
        {
            onUpdate(state);

            ISubtitleDisplaySink[] snapshot;
            lock (_sinksLock)
            {
                if (_sinks.Count == 0)
                {
                    return;
                }

                snapshot = [.. _sinks];
            }

            foreach (var sink in snapshot)
            {
                sink.OnSubtitleChanged(state);
            }
        }
    }
}
