using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Services;

public sealed class ModelManagerService : IDisposable
{
    public ModelCatalogService Catalog { get; }
    public InstalledModelRegistry Registry { get; }
    public ModelDownloadManager Downloader { get; }
    public SafModelImporter SafImporter { get; }
    public EngineHotSwapCoordinator HotSwap { get; }

    public ModelManagerService(
        string modelsRootDirectory,
        HttpClient httpClient,
        IDiskSpaceProbe diskSpaceProbe,
        ISafStreamSource safStreamSource,
        IEngineFactory engineFactory,
        IPipelineExecutionGate pipelineGate,
        Func<string>? embeddedManifestProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelsRootDirectory);

        Catalog = new ModelCatalogService(modelsRootDirectory, httpClient, embeddedManifestProvider);
        Registry = new InstalledModelRegistry(modelsRootDirectory);
        Downloader = new ModelDownloadManager(modelsRootDirectory, httpClient, diskSpaceProbe, Registry);
        SafImporter = new SafModelImporter(modelsRootDirectory, safStreamSource, diskSpaceProbe, Registry);
        HotSwap = new EngineHotSwapCoordinator(engineFactory, pipelineGate);
    }

    public Task<ModelsManifest> LoadCatalogAsync(CancellationToken ct = default)
        => Catalog.LoadCatalogAsync(ct);

    public Task<ModelsManifest> RefreshCatalogAsync(Uri? overrideUrl = null, CancellationToken ct = default)
        => Catalog.RefreshFromRemoteAsync(overrideUrl, ct);

    public Task<IReadOnlyList<InstalledModelRecord>> GetInstalledModelsAsync(CancellationToken ct = default)
        => Registry.GetAllAsync(ct);

    public Task<InstalledModelRecord> DownloadModelAsync(
        ModelDescriptor descriptor,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
        => Downloader.DownloadModelAsync(descriptor, progress, ct);

    public Task<InstalledModelRecord> ImportModelFromSafAsync(
        ModelDescriptor descriptor,
        string contentUri,
        IReadOnlyDictionary<string, string>? companionContentUris = null,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
        => SafImporter.ImportFromSafAsync(descriptor, contentUri, companionContentUris, progress, ct);

    public Task<bool> DeleteModelVersionAsync(string modelId, string version, CancellationToken ct = default)
        => Downloader.DeleteModelVersionAsync(modelId, version, HotSwap.IsModelActive, ct);

    public Task<long> CleanupObsoleteVersionsAsync(string modelId, string keepVersion, CancellationToken ct = default)
        => Downloader.CleanupObsoleteVersionsAsync(modelId, keepVersion, ct);

    public async Task ActivateModelAsync(
        InstalledModelRecord installedModel,
        ModelDescriptor descriptor,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(installedModel);
        ArgumentNullException.ThrowIfNull(descriptor);

        switch (installedModel.Category)
        {
            case ModelCategory.Vad:
                await HotSwap.SwapVadEngineAsync(installedModel, descriptor, ct).ConfigureAwait(false);
                break;
            case ModelCategory.Stt:
                await HotSwap.SwapSttEngineAsync(installedModel, descriptor, ct).ConfigureAwait(false);
                break;
            case ModelCategory.Mt:
                await HotSwap.SwapTranslationEngineAsync(installedModel, descriptor, ct).ConfigureAwait(false);
                break;
            case ModelCategory.Omni:
                await HotSwap.SwapSttEngineAsync(installedModel, descriptor, ct).ConfigureAwait(false);
                await HotSwap.SwapTranslationEngineAsync(installedModel, descriptor, ct).ConfigureAwait(false);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(installedModel), installedModel.Category, "Unsupported model category.");
        }
    }

    public void Dispose()
    {
        HotSwap.Dispose();
    }
}
