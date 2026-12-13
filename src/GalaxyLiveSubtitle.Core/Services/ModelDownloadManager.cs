using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Services;

public sealed class ModelDownloadManager
{
    private readonly string _modelsRootDirectory;
    private readonly HttpClient _httpClient;
    private readonly IDiskSpaceProbe _diskSpaceProbe;
    private readonly InstalledModelRegistry _registry;

    public ModelDownloadManager(
        string modelsRootDirectory,
        HttpClient httpClient,
        IDiskSpaceProbe diskSpaceProbe,
        InstalledModelRegistry registry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelsRootDirectory);
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(diskSpaceProbe);
        ArgumentNullException.ThrowIfNull(registry);

        _modelsRootDirectory = modelsRootDirectory;
        _httpClient = httpClient;
        _diskSpaceProbe = diskSpaceProbe;
        _registry = registry;
    }

    public Task<InstalledModelRecord> DownloadModelAsync(
        ModelDescriptor descriptor,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        return ModelStagingHelper.StageAndRegisterModelAsync(
            _modelsRootDirectory,
            _diskSpaceProbe,
            _registry,
            descriptor,
            openPrimaryStreamAsync: token => _httpClient.GetStreamAsync(descriptor.DownloadUrl, token),
            openCompanionStreamAsync: (companion, token) => _httpClient.GetStreamAsync(companion.DownloadUrl, token),
            importedViaSaf: false,
            progress,
            ct);
    }

    public async Task<bool> DeleteModelVersionAsync(
        string modelId,
        string version,
        Func<string, bool>? isModelActiveGuard = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        if (isModelActiveGuard?.Invoke(modelId) == true)
        {
            throw new InvalidOperationException($"Cannot delete model '{modelId}' (version '{version}') while it is active.");
        }

        var record = await _registry.FindAsync(modelId, version, ct).ConfigureAwait(false);
        if (record is null)
        {
            return false;
        }

        var versionDir = Path.GetDirectoryName(record.PrimaryFilePath);
        if (!string.IsNullOrWhiteSpace(versionDir) && Directory.Exists(versionDir))
        {
            Directory.Delete(versionDir, recursive: true);
        }

        return await _registry.RemoveAsync(modelId, version, ct).ConfigureAwait(false);
    }

    public async Task<long> CleanupObsoleteVersionsAsync(
        string modelId,
        string keepVersion,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keepVersion);

        long reclaimedBytes = 0;

        var obsoleteRecords = await _registry.RemoveWhereAsync(
            r => string.Equals(r.ModelId, modelId, StringComparison.OrdinalIgnoreCase)
                 && !string.Equals(r.Version, keepVersion, StringComparison.OrdinalIgnoreCase),
            ct).ConfigureAwait(false);

        foreach (var record in obsoleteRecords)
        {
            var versionDir = Path.GetDirectoryName(record.PrimaryFilePath);
            if (!string.IsNullOrWhiteSpace(versionDir) && Directory.Exists(versionDir))
            {
                reclaimedBytes += CalculateDirectorySize(versionDir);
                Directory.Delete(versionDir, recursive: true);
            }
        }

        if (Directory.Exists(_modelsRootDirectory))
        {
            foreach (var category in Enum.GetNames<ModelCategory>())
            {
                var modelDir = Path.Combine(_modelsRootDirectory, category.ToLowerInvariant(), modelId);
                if (!Directory.Exists(modelDir))
                {
                    continue;
                }

                foreach (var tmpFile in Directory.GetFiles(modelDir, "*.tmp", SearchOption.AllDirectories))
                {
                    try
                    {
                        var length = new FileInfo(tmpFile).Length;
                        File.Delete(tmpFile);
                        reclaimedBytes += length;
                    }
                    catch (IOException)
                    {
                        // Skip files currently locked by an in-progress transfer.
                    }
                }
            }
        }

        return reclaimedBytes;
    }

    private static long CalculateDirectorySize(string directoryPath)
    {
        long total = 0;
        foreach (var file in Directory.EnumerateFiles(directoryPath, "*", SearchOption.AllDirectories))
        {
            total += new FileInfo(file).Length;
        }

        return total;
    }
}
