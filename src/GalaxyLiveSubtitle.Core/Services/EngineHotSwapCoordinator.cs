using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Services;

public sealed class EngineSwapFailedEventArgs(ModelCategory category, string modelId, Exception exception) : EventArgs
{
    public ModelCategory Category { get; } = category;
    public string ModelId { get; } = modelId;
    public Exception Exception { get; } = exception;
}

public sealed class EngineHotSwapCoordinator : IDisposable
{
    private readonly IEngineFactory _engineFactory;
    private readonly IPipelineExecutionGate _pipelineGate;
    private readonly SemaphoreSlim _swapLock = new(1, 1);

    private IVadEngine? _activeVadEngine;
    private ISttEngine? _activeSttEngine;
    private ITranslationEngine? _activeTranslationEngine;
    private int _disposed;

    public EngineHotSwapCoordinator(IEngineFactory engineFactory, IPipelineExecutionGate pipelineGate)
    {
        ArgumentNullException.ThrowIfNull(engineFactory);
        ArgumentNullException.ThrowIfNull(pipelineGate);

        _engineFactory = engineFactory;
        _pipelineGate = pipelineGate;
    }

    public event EventHandler<EngineSwapFailedEventArgs>? SwapFailed;

    public IVadEngine? ActiveVadEngine => Volatile.Read(ref _activeVadEngine);
    public ISttEngine? ActiveSttEngine => Volatile.Read(ref _activeSttEngine);
    public ITranslationEngine? ActiveTranslationEngine => Volatile.Read(ref _activeTranslationEngine);

    public string? ActiveVadModelId => ActiveVadEngine?.ModelId;
    public string? ActiveSttModelId => ActiveSttEngine?.ModelId;
    public string? ActiveTranslationModelId => ActiveTranslationEngine?.ModelId;

    public bool IsModelActive(string modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            return false;
        }

        return string.Equals(ActiveVadModelId, modelId, StringComparison.OrdinalIgnoreCase)
               || string.Equals(ActiveSttModelId, modelId, StringComparison.OrdinalIgnoreCase)
               || string.Equals(ActiveTranslationModelId, modelId, StringComparison.OrdinalIgnoreCase);
    }

    public Task<IVadEngine> SwapVadEngineAsync(
        InstalledModelRecord newModel,
        ModelDescriptor descriptor,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(newModel);
        ArgumentNullException.ThrowIfNull(descriptor);
        if (newModel.Category != ModelCategory.Vad)
        {
            throw new ArgumentException($"Expected VAD model category, got '{newModel.Category}'.", nameof(newModel));
        }

        return SwapCoreAsync(
            ModelCategory.Vad,
            newModel,
            detachOld: () => Interlocked.Exchange(ref _activeVadEngine, null),
            createNewAsync: token => _engineFactory.CreateVadEngineAsync(newModel, descriptor, token),
            attachNew: engine => Volatile.Write(ref _activeVadEngine, engine),
            ct);
    }

    public Task<ISttEngine> SwapSttEngineAsync(
        InstalledModelRecord newModel,
        ModelDescriptor descriptor,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(newModel);
        ArgumentNullException.ThrowIfNull(descriptor);
        if (newModel.Category is not (ModelCategory.Stt or ModelCategory.Omni))
        {
            throw new ArgumentException($"Expected STT or Omni model category, got '{newModel.Category}'.", nameof(newModel));
        }

        return SwapCoreAsync(
            ModelCategory.Stt,
            newModel,
            detachOld: () => Interlocked.Exchange(ref _activeSttEngine, null),
            createNewAsync: token => _engineFactory.CreateSttEngineAsync(newModel, descriptor, token),
            attachNew: engine => Volatile.Write(ref _activeSttEngine, engine),
            ct);
    }

    public Task<ITranslationEngine> SwapTranslationEngineAsync(
        InstalledModelRecord newModel,
        ModelDescriptor descriptor,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(newModel);
        ArgumentNullException.ThrowIfNull(descriptor);
        if (newModel.Category is not (ModelCategory.Mt or ModelCategory.Omni))
        {
            throw new ArgumentException($"Expected MT or Omni model category, got '{newModel.Category}'.", nameof(newModel));
        }

        return SwapCoreAsync(
            ModelCategory.Mt,
            newModel,
            detachOld: () => Interlocked.Exchange(ref _activeTranslationEngine, null),
            createNewAsync: token => _engineFactory.CreateTranslationEngineAsync(newModel, descriptor, token),
            attachNew: engine => Volatile.Write(ref _activeTranslationEngine, engine),
            ct);
    }

    private async Task<TEngine> SwapCoreAsync<TEngine>(
        ModelCategory category,
        InstalledModelRecord newModel,
        Func<IDisposable?> detachOld,
        Func<CancellationToken, Task<TEngine>> createNewAsync,
        Action<TEngine> attachNew,
        CancellationToken ct)
        where TEngine : class, IDisposable
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        await _swapLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

            // Step 1: Pause pipeline and drain in-flight inference work
            await _pipelineGate.PauseAndDrainAsync(ct).ConfigureAwait(false);
            try
            {
                // Step 2: Explicitly dispose previous engine BEFORE loading new weights (prevents mobile OOM peak)
                var oldEngine = detachOld();
                oldEngine?.Dispose();

                // Step 3: Load new engine and publish reference
                var nextEngine = await createNewAsync(ct).ConfigureAwait(false);
                attachNew(nextEngine);
                return nextEngine;
            }
            catch (Exception ex)
            {
                SwapFailed?.Invoke(this, new EngineSwapFailedEventArgs(category, newModel.ModelId, ex));
                throw;
            }
            finally
            {
                // Step 4: Always resume gate so pipeline never deadlocks on failure
                _pipelineGate.Resume();
            }
        }
        finally
        {
            _swapLock.Release();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _swapLock.Wait();
        try
        {
            Interlocked.Exchange(ref _activeVadEngine, null)?.Dispose();
            Interlocked.Exchange(ref _activeSttEngine, null)?.Dispose();
            Interlocked.Exchange(ref _activeTranslationEngine, null)?.Dispose();
        }
        finally
        {
            _swapLock.Release();
            _swapLock.Dispose();
        }
    }
}
