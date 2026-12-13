using System.Threading.Channels;
using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Core.Services;

namespace GalaxyLiveSubtitle.Core.Inference;

public sealed class SubtitleOrchestrator : IPipelineExecutionGate, IDisposable
{
    private readonly ISubtitleDisplaySink _sink;
    private readonly DynamicVadChunker _chunker;
    private readonly SlidingWindowTranslationContext _translationContext;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _fadeOutDuration;
    private readonly string _defaultPromptTemplate;

    private readonly SemaphoreSlim _processingLock = new(1, 1);
    private readonly Lock _gateLock = new();
    private readonly Lock _vadLock = new();
    private readonly Lock _stateLock = new();

    private Func<IVadEngine?>? _vadProvider;
    private Func<ISttEngine?>? _sttProvider;
    private Func<ITranslationEngine?>? _translationProvider;
    private Func<string?>? _promptTemplateProvider;

    private TaskCompletionSource _resumeSignal = CreateCompletedTcs();
    private volatile bool _isPaused;

    private CancellationTokenSource _seekCts = new();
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
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(sink);

        var opts = options ?? new SubtitleOrchestratorOptions();
        var fadeDuration = opts.FadeOutDuration ?? SubtitleOrchestratorOptions.DefaultFadeOutDuration;
        if (fadeDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), fadeDuration, "FadeOutDuration must be positive.");
        }

        _sink = sink;
        _vadProvider = vadProvider;
        _sttProvider = sttProvider;
        _translationProvider = translationProvider;
        _promptTemplateProvider = promptTemplateProvider;
        _chunker = new DynamicVadChunker(opts.VadOptions);
        _translationContext = new SlidingWindowTranslationContext(opts.ContextWindowSentences);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _fadeOutDuration = fadeDuration;
        _defaultPromptTemplate = string.IsNullOrWhiteSpace(opts.DefaultPromptTemplate)
            ? SlidingWindowTranslationContext.DefaultPromptTemplate
            : opts.DefaultPromptTemplate;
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

        await foreach (var packet in reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            using (packet)
            {
                await ProcessPacketAsync(packet, ct).ConfigureAwait(false);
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

        try
        {
            await _processingLock.WaitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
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
            _processingLock.Release();
            signalToComplete?.TrySetResult();
        }
    }

    private async Task ProcessPacketAsync(AudioFramePacket packet, CancellationToken runCt)
    {
        while (true)
        {
            if (_isPaused)
            {
                Task waitTask;
                lock (_gateLock)
                {
                    waitTask = _resumeSignal.Task;
                }

                await waitTask.WaitAsync(runCt).ConfigureAwait(false);
                continue;
            }

            await _processingLock.WaitAsync(runCt).ConfigureAwait(false);
            try
            {
                if (_isPaused)
                {
                    continue;
                }

                await ProcessPacketCoreAsync(packet, runCt).ConfigureAwait(false);
                return;
            }
            finally
            {
                _processingLock.Release();
            }
        }
    }

    private async Task ProcessPacketCoreAsync(AudioFramePacket packet, CancellationToken runCt)
    {
        if (packet.IsDiscontinuity)
        {
            PerformSeekFlush();
            if (packet.Length == 0)
            {
                return;
            }
        }

        var vadEngine = Volatile.Read(ref _vadProvider)?.Invoke();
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
            await ProcessUtteranceChunkAsync(chunk, runCt).ConfigureAwait(false);
        }
    }

    private async Task ProcessUtteranceChunkAsync(float[] speechChunk, CancellationToken runCt)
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

        SttTranscriptionResult sttResult;
        try
        {
            sttResult = await sttEngine.TranscribeAsync(speechChunk, utteranceCt).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!runCt.IsCancellationRequested)
        {
            return;
        }

        if (utteranceCt.IsCancellationRequested || Volatile.Read(ref _seekEpoch) != epoch)
        {
            return;
        }

        var parsed = SenseVoiceOutputParser.Parse(sttResult);
        if (string.IsNullOrWhiteSpace(parsed.CleanText))
        {
            return;
        }

        var utteranceId = Interlocked.Increment(ref _nextUtteranceId);

        if (!parsed.RequiresTranslation)
        {
            EmitAndScheduleFadeOut(
                new SubtitleState(
                    UtteranceId: utteranceId,
                    Stage: SubtitleStage.FinalKorean,
                    SourceLanguage: parsed.Language,
                    PreviewSourceText: null,
                    PrimaryKoreanText: parsed.CleanText,
                    IsTranslating: false),
                epoch);
            return;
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
            PreviewSourceText: parsed.CleanText,
            PrimaryKoreanText: null,
            IsTranslating: true));

        var translationEngine = Volatile.Read(ref _translationProvider)?.Invoke();
        if (translationEngine is null)
        {
            ScheduleFadeOut(utteranceId, parsed.Language, epoch);
            return;
        }

        var template = Volatile.Read(ref _promptTemplateProvider)?.Invoke();
        if (string.IsNullOrWhiteSpace(template))
        {
            template = _defaultPromptTemplate;
        }

        var prompt = _translationContext.BuildPrompt(template, parsed.Language, parsed.CleanText);

        string translatedRaw;
        try
        {
            translatedRaw = await translationEngine.TranslateAsync(prompt, utteranceCt).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!runCt.IsCancellationRequested)
        {
            return;
        }

        if (utteranceCt.IsCancellationRequested || Volatile.Read(ref _seekEpoch) != epoch)
        {
            return;
        }

        var translatedKorean = translatedRaw?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(translatedKorean))
        {
            ScheduleFadeOut(utteranceId, parsed.Language, epoch);
            return;
        }

        _translationContext.Add(parsed.CleanText, translatedKorean);

        // Stage 2: Replace preview immediately with translated Korean subtitle + 3.5s fade-out timer
        EmitAndScheduleFadeOut(
            new SubtitleState(
                UtteranceId: utteranceId,
                Stage: SubtitleStage.Translated,
                SourceLanguage: parsed.Language,
                PreviewSourceText: parsed.CleanText,
                PrimaryKoreanText: translatedKorean,
                IsTranslating: false),
            epoch);
    }

    private void PerformSeekFlush()
    {
        CancellationTokenSource oldSeekCts;
        ITimer? oldTimer;

        lock (_stateLock)
        {
            Interlocked.Increment(ref _seekEpoch);

            oldSeekCts = _seekCts;
            _seekCts = new CancellationTokenSource();

            oldTimer = _fadeOutTimer;
            _fadeOutTimer = null;
            _activeFadeUtteranceId = 0;
        }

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

    private void EmitAndScheduleFadeOut(SubtitleState state, long expectedEpoch)
    {
        if (Volatile.Read(ref _seekEpoch) != expectedEpoch || Volatile.Read(ref _disposed) != 0)
        {
            return;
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
        lock (_stateLock)
        {
            timerToDispose = _fadeOutTimer;
            _fadeOutTimer = null;
            ctsToDispose = _seekCts;
        }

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
        _processingLock.Dispose();
    }

    private static TaskCompletionSource CreateCompletedTcs()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        tcs.SetResult();
        return tcs;
    }

    private readonly record struct FadeOutToken(long UtteranceId, long Epoch);
}
