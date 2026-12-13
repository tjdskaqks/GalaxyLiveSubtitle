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

    public async Task<InstalledModelRecord> DownloadModelAsync(
        ModelDescriptor descriptor,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        ModelStagingHelper.EnsureSufficientStorage(_diskSpaceProbe, _modelsRootDirectory, descriptor, progress);

        var versionDir = ModelStagingHelper.GetVersionDirectory(_modelsRootDirectory, descriptor);
        Directory.CreateDirectory(versionDir);

        var totalExpectedBytes = descriptor.TotalRequiredBytes;
        var stagedFiles = new List<ModelStagingHelper.StagedFile>();
        var createdTempPaths = new List<string>();
        long totalBytesWritten = 0;

        try
        {
            // Stage primary file
            var primaryTmp = Path.Combine(versionDir, $"{descriptor.FileName}.tmp");
            var primaryFinal = Path.Combine(versionDir, descriptor.FileName);
            createdTempPaths.Add(primaryTmp);

            var primaryWritten = await DownloadSingleFileAsync(
                descriptor.DownloadUrl,
                primaryTmp,
                descriptor.Sha256,
                descriptor.Id,
                descriptor.FileName,
                bytesBeforeFile: totalBytesWritten,
                totalExpectedBytes,
                progress,
                ct).ConfigureAwait(false);

            totalBytesWritten += primaryWritten;
            stagedFiles.Add(new ModelStagingHelper.StagedFile(descriptor.FileName, primaryTmp, primaryFinal, IsPrimary: true));

            // Stage all companion files (e.g., tokens.txt)
            foreach (var companion in descriptor.CompanionFiles)
            {
                var companionTmp = Path.Combine(versionDir, $"{companion.FileName}.tmp");
                var companionFinal = Path.Combine(versionDir, companion.FileName);
                createdTempPaths.Add(companionTmp);

                var companionWritten = await DownloadSingleFileAsync(
                    companion.DownloadUrl,
                    companionTmp,
                    companion.Sha256,
                    descriptor.Id,
                    companion.FileName,
                    bytesBeforeFile: totalBytesWritten,
                    totalExpectedBytes,
                    progress,
                    ct).ConfigureAwait(false);

                totalBytesWritten += companionWritten;
                stagedFiles.Add(new ModelStagingHelper.StagedFile(companion.FileName, companionTmp, companionFinal, IsPrimary: false));
            }

            // All hashes verified -> atomically promote all files into place
            ModelStagingHelper.MoveStagedFilesAtomically(stagedFiles, descriptor.Id, totalBytesWritten, progress);

            var companionPaths = stagedFiles
                .Where(static f => !f.IsPrimary)
                .ToDictionary(static f => f.FileName, static f => f.FinalPath, StringComparer.Ordinal);

            var record = new InstalledModelRecord(
                ModelId: descriptor.Id,
                Category: descriptor.Category,
                EngineType: descriptor.EngineType,
                Version: descriptor.Version,
                PrimaryFilePath: primaryFinal,
                CompanionFilePaths: companionPaths,
                InstalledAtUtc: DateTimeOffset.UtcNow,
                TotalSizeBytes: totalBytesWritten,
                ImportedViaSaf: false);

            await _registry.UpsertAsync(record, ct).ConfigureAwait(false);

            progress?.Report(new DownloadProgress(
                descriptor.Id,
                descriptor.FileName,
                BytesReceived: totalBytesWritten,
                TotalBytes: totalBytesWritten,
                Percentage: 100.0,
                Phase: DownloadPhase.Completed));

            return record;
        }
        catch
        {
            ModelStagingHelper.CleanupTempFiles(createdTempPaths);
            throw;
        }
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

        // Also clean up any stray .tmp files under the model's directory across categories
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
                        var info = new FileInfo(tmpFile);
                        var length = info.Length;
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

    private async Task<long> DownloadSingleFileAsync(
        string downloadUrl,
        string tempPath,
        string expectedSha256,
        string modelId,
        string fileName,
        long bytesBeforeFile,
        long totalExpectedBytes,
        IProgress<DownloadProgress>? progress,
        CancellationToken ct)
    {
        using var response = await _httpClient
            .GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var networkStream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await ModelStagingHelper.StreamHashAndVerifyToTempAsync(
            networkStream,
            tempPath,
            expectedSha256,
            modelId,
            fileName,
            bytesBeforeFile,
            totalExpectedBytes,
            progress,
            ct).ConfigureAwait(false);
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
