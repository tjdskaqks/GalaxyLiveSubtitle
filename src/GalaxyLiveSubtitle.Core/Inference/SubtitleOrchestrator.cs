using System.Text;
using System.Threading.Channels;
using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Core.Engines;
using GalaxyLiveSubtitle.Core.Services;
using GalaxyLiveSubtitle.Core.Transcript;
using GalaxyLiveSubtitle.Core.Ui;

namespace GalaxyLiveSubtitle.Core.Inference;

public sealed class SubtitleOrchestrator : IPipelineExecutionGate, IDisposable
{
    private readonly ISubtitleDisplaySink _sink;
    private DynamicVadChunker _chunker;
    private readonly SlidingWindowTranslationContext _translationContext;
    private readonly TranslationLruCache? _translationCache;
    private readonly SubtitleHistoryStore? _historyStore;
    private readonly DrmSilenceMonitor? _drmSilenceMonitor;
    private readonly int _maxCachedPhraseLength;
    private readonly bool _enableCommonPhraseFastPath;
    private readonly TimeSpan _streamingThrottleInterval;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _fadeOutDuration;
    private readonly string _defaultPromptTemplate;

    private readonly SemaphoreSlim _stage1Lock = new(1, 1);
    private readonly SemaphoreSlim _stage2Lock = new(1, 1);
    private readonly Lock _gateLock = new();
    private readonly Lock _vadLock = new();
    private readonly Lock _stateLock = new();

    private Func<IVadEngine?>? _vadProvider;
    private Func<ISttEngine?>? _sttProvider;
    private Func<ITranslationEngine?>? _translationProvider;
    private Func<string?>? _promptTemplateProvider;
    private string? _lastTranslationModelId;
    private RuntimeConfigSnapshot _runtimeConfig;
    private PerformancePreset? _activeChunkerPreset;
    private long _sessionStartTimestamp;

    private TaskCompletionSource _resumeSignal = CreateCompletedTcs();
    private volatile bool _isPaused;

    private CancellationTokenSource _seekCts = new();
    private MtWorkQueue? _activeMtQueue;
    private ITimer? _fadeOutTimer;
    private long _activeFadeUtteranceId;
    private DetectedLanguage _activeFadeLanguage;
    private long _seekEpoch;
    private long _nextUtteranceId;
    private int _disposed;

    public SubtitleOrchestrator(
        ISubtitleDisplaySink sink,
        Func<IVadEngine?>? vadProvider = null,
        Func<ISttEngine?>? sttProvider = null,
        Func<ITranslationEngine?>? translationProvider = null,
        Func<string?>? promptTemplateProvider = null,
        SubtitleOrchestratorOptions? options = null,
        TimeProvider? timeProvider = null,
        SubtitleHistoryStore? historyStore = null,
        DrmSilenceMonitor? drmSilenceMonitor = null)
    {
        ArgumentNullException.ThrowIfNull(sink);

        var opts = options ?? new SubtitleOrchestratorOptions();
        var fadeDuration = opts.FadeOutDuration ?? SubtitleOrchestratorOptions.DefaultFadeOutDuration;
        if (fadeDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), fadeDuration, "FadeOutDuration must be positive.");
        }

        var streamingThrottle = opts.StreamingThrottleInterval ?? SubtitleOrchestratorOptions.DefaultStreamingThrottleInterval;
        if (streamingThrottle < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), streamingThrottle, "StreamingThrottleInterval must be non-negative.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(opts.TranslationCacheCapacity);
        ArgumentOutOfRangeException.ThrowIfNegative(opts.MaxCachedPhraseLength);

        _sink = sink;
        _vadProvider = vadProvider;
        _sttProvider = sttProvider;
        _translationProvider = translationProvider;
        _promptTemplateProvider = promptTemplateProvider;
        _chunker = new DynamicVadChunker(opts.VadOptions);
        _translationContext = new SlidingWindowTranslationContext(opts.ContextWindowSentences);
        _translationCache = opts.TranslationCacheCapacity > 0
            ? new TranslationLruCache(opts.TranslationCacheCapacity)
            : null;
        _historyStore = historyStore;
        _drmSilenceMonitor = drmSilenceMonitor;
        _maxCachedPhraseLength = opts.MaxCachedPhraseLength;
        _enableCommonPhraseFastPath = opts.EnableCommonPhraseFastPath;
        _streamingThrottleInterval = streamingThrottle;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _sessionStartTimestamp = _timeProvider.GetTimestamp();
        _fadeOutDuration = fadeDuration;
        _defaultPromptTemplate = string.IsNullOrWhiteSpace(opts.DefaultPromptTemplate)
            ? SlidingWindowTranslationContext.DefaultPromptTemplate
            : opts.DefaultPromptTemplate;

        _runtimeConfig = RuntimeConfigSnapshot.CreateDefault(opts.ContextWindowSentences);
    }

    public TranslationLruCache TranslationCache =>
        _translationCache ?? throw new InvalidOperationException("Translation cache is disabled (TranslationCacheCapacity == 0).");

    public void ResetSessionClock()
    {
        Interlocked.Exchange(ref _sessionStartTimestamp, _timeProvider.GetTimestamp());
        _drmSilenceMonitor?.Reset();
    }

    public void UpdateRuntimeSettings(
        SubtitleDisplayMode displayMode,
        SubtitleRuntimePreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        var profile = PerformancePresetProfile.Resolve(preferences.Preset);
        var glossary = SubtitleGlossary.Parse(preferences.GlossaryText);
        var nextConfig = new RuntimeConfigSnapshot(
            DisplayMode: displayMode,
            AudioSource: preferences.AudioSource,
            LanguageHint: preferences.LanguageHint,
            PresetProfile: profile,
            MaxContextSentences: profile.MaxContextSentences,
            FilterOptions: preferences.ToFilterOptions(),
            Glossary: glossary,
            GlossaryHintBlock: glossary.FormatPromptHint(),
            GlossaryRawText: preferences.GlossaryText ?? string.Empty);

        var previous = Interlocked.Exchange(ref _runtimeConfig, nextConfig);

        if (!string.Equals(previous.GlossaryRawText, nextConfig.GlossaryRawText, StringComparison.Ordinal) ||
            previous.FilterOptions.MaskProfanity != nextConfig.FilterOptions.MaskProfanity)
        {
            _translationCache?.Clear();
        }

        if (_activeChunkerPreset != profile.Preset)
        {
            lock (_vadLock)
            {
                if (_activeChunkerPreset != profile.Preset && Volatile.Read(ref _disposed) == 0)
                {
                    var oldChunker = _chunker;
                    _chunker = new DynamicVadChunker(profile.ToVadChunkingOptions());
                    _activeChunkerPreset = profile.Preset;
                    oldChunker.Dispose();
                }
            }
        }

        if (Volatile.Read(ref _translationProvider)?.Invoke() is LlamaSharpTranslationEngine llamaEngine)
        {
            llamaEngine.SetMaxTokens(profile.MaxTokens);
        }
    }

    public void AttachCoordinator(
        EngineHotSwapCoordinator coordinator,
        Func<string?>? promptTemplateProvider = null)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        Volatile.Write(ref _vadProvider, () => coordinator.ActiveVadEngine);
        Volatile.Write(ref _sttProvider, () => coordinator.ActiveSttEngine);
        Volatile.Write(ref _translationProvider, () => coordinator.ActiveTranslationEngine);
        if (promptTemplateProvider is not null)
        {
            Volatile.Write(ref _promptTemplateProvider, promptTemplateProvider);
        }
    }

    public async Task RunAsync(ChannelReader<AudioFramePacket> reader, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var mtQueue = new MtWorkQueue();
        lock (_stateLock)
        {
            _activeMtQueue = mtQueue;
        }

        var mtWorkerTask = RunTranslationWorkerAsync(mtQueue, ct);
        try
        {
            await foreach (var packet in reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                using (packet)
                {
                    await ProcessPacketStage1Async(packet, mtQueue, ct).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            mtQueue.Complete();
        }

        try
        {
            await mtWorkerTask.ConfigureAwait(false);
        }
        finally
        {
            lock (_stateLock)
            {
                if (ReferenceEquals(_activeMtQueue, mtQueue))
                {
                    _activeMtQueue = null;
                }
            }
        }
    }

    public void NotifySeek()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        PerformSeekFlush();
    }

    public async Task PauseAndDrainAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        lock (_gateLock)
        {
            if (!_isPaused)
            {
                _isPaused = true;
                _resumeSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        var acquiredStage1 = false;
        var acquiredStage2 = false;
        try
        {
            await _stage1Lock.WaitAsync(ct).ConfigureAwait(false);
            acquiredStage1 = true;

            await _stage2Lock.WaitAsync(ct).ConfigureAwait(false);
            acquiredStage2 = true;
        }
        catch
        {
            if (acquiredStage2)
            {
                _stage2Lock.Release();
            }

            if (acquiredStage1)
            {
                _stage1Lock.Release();
            }

            lock (_gateLock)
            {
                if (_isPaused)
                {
                    _isPaused = false;
                    _resumeSignal.TrySetResult();
                }
            }

            throw;
        }
    }

    public void Resume()
    {
        var shouldRelease = false;
        TaskCompletionSource? signalToComplete = null;

        lock (_gateLock)
        {
            if (_isPaused)
            {
                _isPaused = false;
                shouldRelease = true;
                signalToComplete = _resumeSignal;
            }
        }

        if (shouldRelease)
        {
            _stage2Lock.Release();
            _stage1Lock.Release();
            signalToComplete?.TrySetResult();
        }
    }

    private async Task WaitWhilePausedAsync(CancellationToken ct)
    {
        Task waitTask;
        lock (_gateLock)
        {
            waitTask = _resumeSignal.Task;
        }

        await waitTask.WaitAsync(ct).ConfigureAwait(false);
    }

    private async Task ProcessPacketStage1Async(AudioFramePacket packet, MtWorkQueue mtQueue, CancellationToken runCt)
    {
        while (true)
        {
            if (_isPaused)
            {
                await WaitWhilePausedAsync(runCt).ConfigureAwait(false);
                continue;
            }

            await _stage1Lock.WaitAsync(runCt).ConfigureAwait(false);
            try
            {
                if (_isPaused)
                {
                    continue;
                }

                await ProcessPacketCoreAsync(packet, mtQueue, runCt).ConfigureAwait(false);
                return;
            }
            finally
            {
                _stage1Lock.Release();
            }
        }
    }

    private async Task ProcessPacketCoreAsync(AudioFramePacket packet, MtWorkQueue mtQueue, CancellationToken runCt)
    {
        var vadEngine = Volatile.Read(ref _vadProvider)?.Invoke();

        if (packet.IsDiscontinuity)
        {
            // Immediately discard partial pre-seek speech in Stage 1 so post-seek audio starts clean,
            // and enqueue a SeekBarrier so Stage 2 clears context/timer in exact stream order.
            lock (_vadLock)
            {
                _chunker.Reset(vadEngine);
            }

            mtQueue.EnqueueSeekBarrier(MtWorkItem.CreateSeekBarrier());

            if (packet.Length == 0)
            {
                return;
            }
        }

        var config = Volatile.Read(ref _runtimeConfig);
        if (packet.Length > 0)
        {
            _drmSilenceMonitor?.ObserveFrame(packet.Span, config.AudioSource);
        }

        if (vadEngine is null || packet.Length == 0)
        {
            return;
        }

        IReadOnlyList<float[]> chunks;
        lock (_vadLock)
        {
            chunks = _chunker.ProcessFrame(packet.Span, vadEngine);
        }

        foreach (var chunk in chunks)
        {
            await TranscribeChunkStage1Async(chunk, mtQueue, runCt).ConfigureAwait(false);
        }
    }

    private async Task TranscribeChunkStage1Async(float[] speechChunk, MtWorkQueue mtQueue, CancellationToken runCt)
    {
        var sttEngine = Volatile.Read(ref _sttProvider)?.Invoke();
        if (sttEngine is null)
        {
            return;
        }

        long epoch;
        CancellationToken seekToken;
        lock (_stateLock)
        {
            epoch = Volatile.Read(ref _seekEpoch);
            seekToken = _seekCts.Token;
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(runCt, seekToken);
        var utteranceCt = linkedCts.Token;

        var config = Volatile.Read(ref _runtimeConfig);
        var sttLangHint = MapSttLanguageHint(config.LanguageHint);

        SttTranscriptionResult sttResult;
        try
        {
            sttResult = await sttEngine.TranscribeAsync(speechChunk, sttLangHint, utteranceCt).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!runCt.IsCancellationRequested)
        {
            return;
        }

        if (utteranceCt.IsCancellationRequested || Volatile.Read(ref _seekEpoch) != epoch)
        {
            return;
        }

        var parsed = SenseVoiceOutputParser.Parse(sttResult, config.LanguageHint);
        var filteredStt = SubtitleTextFilter.FilterSttOutput(sttResult.RawText, parsed.CleanText, config.FilterOptions);
        if (filteredStt.IsSuppressed || string.IsNullOrWhiteSpace(filteredStt.Text))
        {
            return;
        }

        var utteranceId = Interlocked.Increment(ref _nextUtteranceId);
        mtQueue.EnqueueUtterance(MtWorkItem.CreateUtterance(
            utteranceId: utteranceId,
            epoch: epoch,
            parsed: parsed,
            filteredStt: filteredStt,
            config: config));
    }

    private async Task RunTranslationWorkerAsync(MtWorkQueue mtQueue, CancellationToken runCt)
    {
        while (true)
        {
            var (hasItem, item) = await mtQueue.ReadNextAsync(runCt).ConfigureAwait(false);
            if (!hasItem)
            {
                break;
            }

            await ProcessMtWorkItemAsync(item, runCt).ConfigureAwait(false);
        }
    }

    private async Task ProcessMtWorkItemAsync(MtWorkItem item, CancellationToken runCt)
    {
        while (true)
        {
            if (_isPaused)
            {
                await WaitWhilePausedAsync(runCt).ConfigureAwait(false);
                continue;
            }

            await _stage2Lock.WaitAsync(runCt).ConfigureAwait(false);
            try
            {
                if (_isPaused)
                {
                    continue;
                }

                await ProcessMtWorkItemCoreAsync(item, runCt).ConfigureAwait(false);
                return;
            }
            finally
            {
                _stage2Lock.Release();
            }
        }
    }

    private async Task ProcessMtWorkItemCoreAsync(MtWorkItem item, CancellationToken runCt)
    {
        if (item.IsSeekBarrier)
        {
            CancelFadeOutTimer();
            _translationContext.Clear();

            var clearedId = Interlocked.Increment(ref _nextUtteranceId);
            _sink.OnSubtitleChanged(new SubtitleState(
                UtteranceId: clearedId,
                Stage: SubtitleStage.Cleared,
                SourceLanguage: DetectedLanguage.Unknown,
                PreviewSourceText: null,
                PrimaryKoreanText: null,
                IsTranslating: false));
            return;
        }

        var epoch = item.Epoch;
        if (Volatile.Read(ref _seekEpoch) != epoch)
        {
            return;
        }

        var parsed = item.Parsed;
        var filteredStt = item.FilteredStt;
        var config = item.Config;
        var utteranceId = item.UtteranceId;

        if (filteredStt.IsSoundEventOnly)
        {
            EmitAndScheduleFadeOut(
                new SubtitleState(
                    UtteranceId: utteranceId,
                    Stage: SubtitleStage.FinalKorean,
                    SourceLanguage: parsed.Language,
                    PreviewSourceText: null,
                    PrimaryKoreanText: filteredStt.Text,
                    IsTranslating: false),
                epoch,
                recordHistory: true,
                historySourceText: null,
                historyKoreanText: filteredStt.Text);
            return;
        }

        if (config.DisplayMode == SubtitleDisplayMode.OriginalOnly || !parsed.RequiresTranslation)
        {
            var isForeignOriginalOnly = config.DisplayMode == SubtitleDisplayMode.OriginalOnly && parsed.RequiresTranslation;
            EmitAndScheduleFadeOut(
                new SubtitleState(
                    UtteranceId: utteranceId,
                    Stage: SubtitleStage.FinalKorean,
                    SourceLanguage: parsed.Language,
                    PreviewSourceText: null,
                    PrimaryKoreanText: filteredStt.Text,
                    IsTranslating: false),
                epoch,
                recordHistory: true,
                historySourceText: isForeignOriginalOnly ? filteredStt.Text : null,
                historyKoreanText: isForeignOriginalOnly ? null : filteredStt.Text);
            return;
        }

        var translationEngine = Volatile.Read(ref _translationProvider)?.Invoke();

        // 0ms curated spoken-phrase fast-path across JA/EN/ZH (bypassed whenever user glossary is active).
        if (translationEngine is not null &&
            _enableCommonPhraseFastPath &&
            config.Glossary.IsEmpty &&
            CommonSubtitlePhraseBank.TryTranslate(parsed.Language, filteredStt.Text, out var instantPhraseKorean))
        {
            var filteredInstant = SubtitleTextFilter.FilterTranslatedOutput(instantPhraseKorean, config.FilterOptions);
            if (!filteredInstant.IsSuppressed && !string.IsNullOrWhiteSpace(filteredInstant.Text))
            {
                CancelFadeOutTimer();
                if (Volatile.Read(ref _seekEpoch) != epoch)
                {
                    return;
                }

                if (config.MaxContextSentences > 0)
                {
                    _translationContext.Add(filteredStt.Text, filteredInstant.Text);
                }

                EmitAndScheduleFadeOut(
                    new SubtitleState(
                        UtteranceId: utteranceId,
                        Stage: SubtitleStage.Translated,
                        SourceLanguage: parsed.Language,
                        PreviewSourceText: filteredStt.Text,
                        PrimaryKoreanText: filteredInstant.Text,
                        IsTranslating: false),
                    epoch,
                    recordHistory: true,
                    historySourceText: filteredStt.Text,
                    historyKoreanText: filteredInstant.Text);
                return;
            }
        }

        var cacheEligible = false;
        if (translationEngine is not null && _translationCache is not null)
        {
            var currentModelId = translationEngine.ModelId;
            if (_lastTranslationModelId is not null &&
                !string.Equals(_lastTranslationModelId, currentModelId, StringComparison.Ordinal))
            {
                _translationCache.Clear();
            }

            _lastTranslationModelId = currentModelId;
            cacheEligible = config.MaxContextSentences == 0 ||
                            _translationContext.Count == 0 ||
                            filteredStt.Text.Length <= _maxCachedPhraseLength;

            if (cacheEligible && _translationCache.TryGet(parsed.Language, filteredStt.Text, out var cachedKorean))
            {
                CancelFadeOutTimer();
                if (Volatile.Read(ref _seekEpoch) != epoch)
                {
                    return;
                }

                if (config.MaxContextSentences > 0)
                {
                    _translationContext.Add(filteredStt.Text, cachedKorean);
                }

                // Fast-path: 0ms instant translated subtitle bypassing PreviewOriginal and LLM decode
                EmitAndScheduleFadeOut(
                    new SubtitleState(
                        UtteranceId: utteranceId,
                        Stage: SubtitleStage.Translated,
                        SourceLanguage: parsed.Language,
                        PreviewSourceText: filteredStt.Text,
                        PrimaryKoreanText: cachedKorean,
                        IsTranslating: false),
                    epoch,
                    recordHistory: true,
                    historySourceText: filteredStt.Text,
                    historyKoreanText: cachedKorean);
                return;
            }
        }

        // Stage 1: Immediate 0ms original-language preview BEFORE invoking MT engine
        CancelFadeOutTimer();
        if (Volatile.Read(ref _seekEpoch) != epoch)
        {
            return;
        }

        _sink.OnSubtitleChanged(new SubtitleState(
            UtteranceId: utteranceId,
            Stage: SubtitleStage.PreviewOriginal,
            SourceLanguage: parsed.Language,
            PreviewSourceText: filteredStt.Text,
            PrimaryKoreanText: null,
            IsTranslating: true));

        if (translationEngine is null)
        {
            ScheduleFadeOut(utteranceId, parsed.Language, epoch);
            return;
        }

        CancellationToken seekToken;
        lock (_stateLock)
        {
            if (Volatile.Read(ref _seekEpoch) != epoch)
            {
                return;
            }

            seekToken = _seekCts.Token;
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(runCt, seekToken);
        var utteranceCt = linkedCts.Token;

        var template = Volatile.Read(ref _promptTemplateProvider)?.Invoke();
        if (string.IsNullOrWhiteSpace(template))
        {
            template = _defaultPromptTemplate;
        }

        var prompt = _translationContext.BuildPrompt(
            template,
            parsed.Language,
            filteredStt.Text,
            config.GlossaryHintBlock,
            config.MaxContextSentences);

        string translatedRaw;
        try
        {
            if (translationEngine is IStreamingTranslationEngine streamingEngine)
            {
                var (systemPrefix, userTurnPrompt) = LlamaPromptSplitter.SplitSystemPrefixAndUserTurn(prompt);
                translatedRaw = await ConsumeStreamingTranslationAsync(
                    streamingEngine,
                    systemPrefix,
                    userTurnPrompt,
                    utteranceId,
                    parsed.Language,
                    filteredStt.Text,
                    epoch,
                    utteranceCt).ConfigureAwait(false);
            }
            else
            {
                translatedRaw = await translationEngine.TranslateAsync(prompt, utteranceCt).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!runCt.IsCancellationRequested)
        {
            return;
        }

        if (utteranceCt.IsCancellationRequested || Volatile.Read(ref _seekEpoch) != epoch)
        {
            return;
        }

        var withGlossary = config.Glossary.Apply(translatedRaw?.Trim() ?? string.Empty);
        var filteredTranslation = SubtitleTextFilter.FilterTranslatedOutput(withGlossary, config.FilterOptions);
        if (filteredTranslation.IsSuppressed || string.IsNullOrWhiteSpace(filteredTranslation.Text))
        {
            ScheduleFadeOut(utteranceId, parsed.Language, epoch);
            return;
        }

        var translatedKorean = filteredTranslation.Text;

        if (cacheEligible && _translationCache is not null)
        {
            _translationCache.Set(parsed.Language, filteredStt.Text, translatedKorean);
        }

        if (config.MaxContextSentences > 0)
        {
            _translationContext.Add(filteredStt.Text, translatedKorean);
        }

        // Stage 2: Finalize translated Korean subtitle + 3.5s fade-out timer
        EmitAndScheduleFadeOut(
            new SubtitleState(
                UtteranceId: utteranceId,
                Stage: SubtitleStage.Translated,
                SourceLanguage: parsed.Language,
                PreviewSourceText: filteredStt.Text,
                PrimaryKoreanText: translatedKorean,
                IsTranslating: false),
            epoch,
            recordHistory: true,
            historySourceText: filteredStt.Text,
            historyKoreanText: translatedKorean);
    }

    private async Task<string> ConsumeStreamingTranslationAsync(
        IStreamingTranslationEngine streamingEngine,
        string systemPrefix,
        string userTurnPrompt,
        long utteranceId,
        DetectedLanguage sourceLanguage,
        string previewSourceText,
        long expectedEpoch,
        CancellationToken utteranceCt)
    {
        var sb = new StringBuilder(128);
        var hasEmittedChunk = false;
        long lastEmitTimestamp = 0;
        string? lastEmittedText = null;

        await foreach (var delta in streamingEngine
            .TranslateStreamingAsync(systemPrefix, userTurnPrompt, utteranceCt)
            .ConfigureAwait(false))
        {
            if (utteranceCt.IsCancellationRequested || Volatile.Read(ref _seekEpoch) != expectedEpoch)
            {
                return string.Empty;
            }

            if (string.IsNullOrEmpty(delta))
            {
                continue;
            }

            sb.Append(delta);
            var partial = sb.ToString().Trim();
            if (string.IsNullOrEmpty(partial) || string.Equals(partial, lastEmittedText, StringComparison.Ordinal))
            {
                continue;
            }

            var now = _timeProvider.GetTimestamp();
            if (!hasEmittedChunk || _timeProvider.GetElapsedTime(lastEmitTimestamp, now) >= _streamingThrottleInterval)
            {
                if (Volatile.Read(ref _seekEpoch) != expectedEpoch || Volatile.Read(ref _disposed) != 0)
                {
                    return string.Empty;
                }

                _sink.OnSubtitleChanged(new SubtitleState(
                    UtteranceId: utteranceId,
                    Stage: SubtitleStage.StreamingTranslation,
                    SourceLanguage: sourceLanguage,
                    PreviewSourceText: previewSourceText,
                    PrimaryKoreanText: partial,
                    IsTranslating: true));

                hasEmittedChunk = true;
                lastEmitTimestamp = now;
                lastEmittedText = partial;
            }
        }

        return sb.ToString();
    }

    private void PerformSeekFlush()
    {
        CancellationTokenSource oldSeekCts;
        ITimer? oldTimer;
        MtWorkQueue? activeQueue;

        lock (_stateLock)
        {
            Interlocked.Increment(ref _seekEpoch);

            oldSeekCts = _seekCts;
            _seekCts = new CancellationTokenSource();

            oldTimer = _fadeOutTimer;
            _fadeOutTimer = null;
            _activeFadeUtteranceId = 0;
            activeQueue = _activeMtQueue;
        }

        activeQueue?.ClearPendingUtterances();

        try
        {
            oldSeekCts.Cancel();
        }
        finally
        {
            oldSeekCts.Dispose();
        }

        oldTimer?.Dispose();

        _translationContext.Clear();

        var activeVad = Volatile.Read(ref _vadProvider)?.Invoke();
        lock (_vadLock)
        {
            _chunker.Reset(activeVad);
        }

        var clearedId = Interlocked.Increment(ref _nextUtteranceId);
        _sink.OnSubtitleChanged(new SubtitleState(
            UtteranceId: clearedId,
            Stage: SubtitleStage.Cleared,
            SourceLanguage: DetectedLanguage.Unknown,
            PreviewSourceText: null,
            PrimaryKoreanText: null,
            IsTranslating: false));
    }

    private void EmitAndScheduleFadeOut(
        SubtitleState state,
        long expectedEpoch,
        bool recordHistory = false,
        string? historySourceText = null,
        string? historyKoreanText = null)
    {
        if (Volatile.Read(ref _seekEpoch) != expectedEpoch || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (recordHistory && _historyStore is not null)
        {
            var startTimestamp = Interlocked.Read(ref _sessionStartTimestamp);
            var elapsed = _timeProvider.GetElapsedTime(startTimestamp);
            _historyStore.Record(
                sourceLanguage: state.SourceLanguage,
                sourceText: historySourceText,
                translatedKoreanText: historyKoreanText,
                startOffset: elapsed,
                endOffset: null,
                recordedAtUtc: _timeProvider.GetUtcNow(),
                defaultDuration: _fadeOutDuration);
        }

        _sink.OnSubtitleChanged(state);
        ScheduleFadeOut(state.UtteranceId, state.SourceLanguage, expectedEpoch);
    }

    private void ScheduleFadeOut(long utteranceId, DetectedLanguage language, long expectedEpoch)
    {
        ITimer? oldTimer;
        lock (_stateLock)
        {
            if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _seekEpoch) != expectedEpoch)
            {
                return;
            }

            oldTimer = _fadeOutTimer;
            _activeFadeUtteranceId = utteranceId;
            _activeFadeLanguage = language;

            var state = new FadeOutToken(utteranceId, expectedEpoch);
            _fadeOutTimer = _timeProvider.CreateTimer(
                callback: OnFadeOutTimerElapsed,
                state: state,
                dueTime: _fadeOutDuration,
                period: Timeout.InfiniteTimeSpan);
        }

        oldTimer?.Dispose();
    }

    private void CancelFadeOutTimer()
    {
        ITimer? oldTimer;
        lock (_stateLock)
        {
            oldTimer = _fadeOutTimer;
            _fadeOutTimer = null;
            _activeFadeUtteranceId = 0;
        }

        oldTimer?.Dispose();
    }

    private void OnFadeOutTimerElapsed(object? state)
    {
        if (state is not FadeOutToken token)
        {
            return;
        }

        ITimer? timerToDispose;
        DetectedLanguage language;
        lock (_stateLock)
        {
            if (Volatile.Read(ref _disposed) != 0 ||
                Volatile.Read(ref _seekEpoch) != token.Epoch ||
                _activeFadeUtteranceId != token.UtteranceId)
            {
                return;
            }

            timerToDispose = _fadeOutTimer;
            _fadeOutTimer = null;
            _activeFadeUtteranceId = 0;
            language = _activeFadeLanguage;
        }

        timerToDispose?.Dispose();

        _sink.OnSubtitleChanged(new SubtitleState(
            UtteranceId: token.UtteranceId,
            Stage: SubtitleStage.FadedOut,
            SourceLanguage: language,
            PreviewSourceText: null,
            PrimaryKoreanText: null,
            IsTranslating: false));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        ITimer? timerToDispose;
        CancellationTokenSource ctsToDispose;
        MtWorkQueue? activeQueue;
        lock (_stateLock)
        {
            timerToDispose = _fadeOutTimer;
            _fadeOutTimer = null;
            ctsToDispose = _seekCts;
            activeQueue = _activeMtQueue;
            _activeMtQueue = null;
        }

        activeQueue?.Complete();
        timerToDispose?.Dispose();
        try
        {
            ctsToDispose.Cancel();
        }
        finally
        {
            ctsToDispose.Dispose();
        }

        Resume();
        lock (_vadLock)
        {
            _chunker.Dispose();
        }
        _stage1Lock.Dispose();
        _stage2Lock.Dispose();
    }

    private static TaskCompletionSource CreateCompletedTcs()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        tcs.SetResult();
        return tcs;
    }

    private static string? MapSttLanguageHint(SpokenLanguageHint hint) => hint switch
    {
        SpokenLanguageHint.Ko => "ko",
        SpokenLanguageHint.En => "en",
        SpokenLanguageHint.Ja => "ja",
        SpokenLanguageHint.Zh => "zh",
        _ => null
    };

    private readonly record struct FadeOutToken(long UtteranceId, long Epoch);

    private readonly record struct MtWorkItem(
        bool IsSeekBarrier,
        long UtteranceId,
        long Epoch,
        ParsedTranscription Parsed,
        SubtitleFilterResult FilteredStt,
        RuntimeConfigSnapshot Config)
    {
        public static MtWorkItem CreateSeekBarrier()
            => new(true, 0, 0, default!, default!, default!);

        public static MtWorkItem CreateUtterance(
            long utteranceId,
            long epoch,
            ParsedTranscription parsed,
            SubtitleFilterResult filteredStt,
            RuntimeConfigSnapshot config)
            => new(false, utteranceId, epoch, parsed, filteredStt, config);
    }

    /// <summary>
    /// Bounded-lag work queue decoupling Stage 1 (VAD + STT) from Stage 2 (MT + Display).
    /// Caps pending untranslated utterances to keep live latency tight while guaranteeing
    /// SeekBarrier markers are never dropped.
    /// </summary>
    private sealed class MtWorkQueue
    {
        private const int MaxQueuedUtterances = 2;

        private readonly Lock _lock = new();
        private readonly LinkedList<MtWorkItem> _items = new();
        private TaskCompletionSource? _waiter;
        private int _queuedUtterances;
        private bool _completed;

        public void EnqueueUtterance(MtWorkItem item)
        {
            TaskCompletionSource? waiterToWake = null;
            lock (_lock)
            {
                if (_completed)
                {
                    return;
                }

                while (_queuedUtterances >= MaxQueuedUtterances)
                {
                    if (!RemoveOldestUtteranceLocked())
                    {
                        break;
                    }
                }

                _items.AddLast(item);
                _queuedUtterances++;
                waiterToWake = TakeWaiterLocked();
            }

            waiterToWake?.TrySetResult();
        }

        public void EnqueueSeekBarrier(MtWorkItem barrier)
        {
            TaskCompletionSource? waiterToWake = null;
            lock (_lock)
            {
                if (_completed)
                {
                    return;
                }

                _items.AddLast(barrier);
                waiterToWake = TakeWaiterLocked();
            }

            waiterToWake?.TrySetResult();
        }

        public void ClearPendingUtterances()
        {
            lock (_lock)
            {
                var node = _items.First;
                while (node is not null)
                {
                    var next = node.Next;
                    if (!node.Value.IsSeekBarrier)
                    {
                        _items.Remove(node);
                        _queuedUtterances = Math.Max(0, _queuedUtterances - 1);
                    }

                    node = next;
                }
            }
        }

        public void Complete()
        {
            TaskCompletionSource? waiterToWake = null;
            lock (_lock)
            {
                _completed = true;
                waiterToWake = TakeWaiterLocked();
            }

            waiterToWake?.TrySetResult();
        }

        public async Task<(bool HasItem, MtWorkItem Item)> ReadNextAsync(CancellationToken ct)
        {
            while (true)
            {
                Task waitTask;
                lock (_lock)
                {
                    if (_items.First is { } first)
                    {
                        var item = first.Value;
                        _items.RemoveFirst();
                        if (!item.IsSeekBarrier)
                        {
                            _queuedUtterances = Math.Max(0, _queuedUtterances - 1);
                        }

                        return (true, item);
                    }

                    if (_completed)
                    {
                        return (false, default);
                    }

                    _waiter ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    waitTask = _waiter.Task;
                }

                await waitTask.WaitAsync(ct).ConfigureAwait(false);
            }
        }

        private bool RemoveOldestUtteranceLocked()
        {
            var node = _items.First;
            while (node is not null)
            {
                if (!node.Value.IsSeekBarrier)
                {
                    _items.Remove(node);
                    _queuedUtterances = Math.Max(0, _queuedUtterances - 1);
                    return true;
                }

                node = node.Next;
            }

            return false;
        }

        private TaskCompletionSource? TakeWaiterLocked()
        {
            var waiter = _waiter;
            _waiter = null;
            return waiter;
        }
    }

    private sealed record RuntimeConfigSnapshot(
        SubtitleDisplayMode DisplayMode,
        AudioSourceMode AudioSource,
        SpokenLanguageHint LanguageHint,
        PerformancePresetProfile PresetProfile,
        int MaxContextSentences,
        SubtitleFilterOptions FilterOptions,
        SubtitleGlossary Glossary,
        string GlossaryHintBlock,
        string GlossaryRawText)
    {
        public static RuntimeConfigSnapshot CreateDefault(int defaultContextSentences)
        {
            var balanced = PerformancePresetProfile.Resolve(PerformancePreset.Balanced);
            return new RuntimeConfigSnapshot(
                DisplayMode: SubtitleDisplayMode.Bilingual,
                AudioSource: AudioSourceMode.InternalMedia,
                LanguageHint: SpokenLanguageHint.Auto,
                PresetProfile: balanced,
                MaxContextSentences: defaultContextSentences,
                FilterOptions: SubtitleFilterOptions.Default,
                Glossary: SubtitleGlossary.Empty,
                GlossaryHintBlock: string.Empty,
                GlossaryRawText: string.Empty);
        }
    }
}
