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
        => !string.IsNullOrWhiteSpace(modelId)
           && (string.Equals(ActiveVadModelId, modelId, StringComparison.OrdinalIgnoreCase)
               || string.Equals(ActiveSttModelId, modelId, StringComparison.OrdinalIgnoreCase)
               || string.Equals(ActiveTranslationModelId, modelId, StringComparison.OrdinalIgnoreCase));

    public Task<IVadEngine> SwapVadEngineAsync(InstalledModelRecord newModel, ModelDescriptor descriptor, CancellationToken ct = default)
        => SwapSlotAsync(
            ModelCategory.Vad,
            newModel,
            descriptor,
            detachOld: () => Interlocked.Exchange(ref _activeVadEngine, null),
            createNewAsync: _engineFactory.CreateVadEngineAsync,
            attachNew: engine => Volatile.Write(ref _activeVadEngine, engine),
            ct);

    public Task<ISttEngine> SwapSttEngineAsync(InstalledModelRecord newModel, ModelDescriptor descriptor, CancellationToken ct = default)
        => SwapSlotAsync(
            ModelCategory.Stt,
            newModel,
            descriptor,
            detachOld: () => Interlocked.Exchange(ref _activeSttEngine, null),
            createNewAsync: _engineFactory.CreateSttEngineAsync,
            attachNew: engine => Volatile.Write(ref _activeSttEngine, engine),
            ct);

    public Task<ITranslationEngine> SwapTranslationEngineAsync(InstalledModelRecord newModel, ModelDescriptor descriptor, CancellationToken ct = default)
        => SwapSlotAsync(
            ModelCategory.Mt,
            newModel,
            descriptor,
            detachOld: () => Interlocked.Exchange(ref _activeTranslationEngine, null),
            createNewAsync: _engineFactory.CreateTranslationEngineAsync,
            attachNew: engine => Volatile.Write(ref _activeTranslationEngine, engine),
            ct);

    public async Task UnloadSlotAsync(ModelCategory category, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        await _swapLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

            await _pipelineGate.PauseAndDrainAsync(ct).ConfigureAwait(false);
            try
            {
                if (category.SupportsVad())
                {
                    Interlocked.Exchange(ref _activeVadEngine, null)?.Dispose();
                }

                if (category.SupportsStt())
                {
                    Interlocked.Exchange(ref _activeSttEngine, null)?.Dispose();
                }

                if (category.SupportsTranslation())
                {
                    Interlocked.Exchange(ref _activeTranslationEngine, null)?.Dispose();
                }
            }
            finally
            {
                _pipelineGate.Resume();
            }
        }
        finally
        {
            _swapLock.Release();
        }
    }

    private Task<TEngine> SwapSlotAsync<TEngine>(
        ModelCategory targetSlot,
        InstalledModelRecord newModel,
        ModelDescriptor descriptor,
        Func<IDisposable?> detachOld,
        Func<InstalledModelRecord, ModelDescriptor, CancellationToken, Task<TEngine>> createNewAsync,
        Action<TEngine> attachNew,
        CancellationToken ct)
        where TEngine : class, IDisposable
    {
        ArgumentNullException.ThrowIfNull(newModel);
        ArgumentNullException.ThrowIfNull(descriptor);
        if (!newModel.Category.IsValidForRole(targetSlot))
        {
            throw new ArgumentException($"Model category '{newModel.Category}' is not valid for '{targetSlot}' slot.", nameof(newModel));
        }

        return ExecuteSwapAsync(targetSlot, newModel, descriptor, detachOld, createNewAsync, attachNew, ct);
    }

    private async Task<TEngine> ExecuteSwapAsync<TEngine>(
        ModelCategory category,
        InstalledModelRecord newModel,
        ModelDescriptor descriptor,
        Func<IDisposable?> detachOld,
        Func<InstalledModelRecord, ModelDescriptor, CancellationToken, Task<TEngine>> createNewAsync,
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
                detachOld()?.Dispose();

                // Step 3: Load new engine and publish reference
                var nextEngine = await createNewAsync(newModel, descriptor, ct).ConfigureAwait(false);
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
