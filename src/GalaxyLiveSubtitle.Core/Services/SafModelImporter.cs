using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Services;

public sealed class SafModelImporter
{
    private readonly string _modelsRootDirectory;
    private readonly ISafStreamSource _safStreamSource;
    private readonly IDiskSpaceProbe _diskSpaceProbe;
    private readonly InstalledModelRegistry _registry;

    public SafModelImporter(
        string modelsRootDirectory,
        ISafStreamSource safStreamSource,
        IDiskSpaceProbe diskSpaceProbe,
        InstalledModelRegistry registry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelsRootDirectory);
        ArgumentNullException.ThrowIfNull(safStreamSource);
        ArgumentNullException.ThrowIfNull(diskSpaceProbe);
        ArgumentNullException.ThrowIfNull(registry);

        _modelsRootDirectory = modelsRootDirectory;
        _safStreamSource = safStreamSource;
        _diskSpaceProbe = diskSpaceProbe;
        _registry = registry;
    }

    public async Task<InstalledModelRecord> ImportFromSafAsync(
        ModelDescriptor descriptor,
        string contentUri,
        IReadOnlyDictionary<string, string>? companionContentUris = null,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentUri);

        // Validate companion URIs upfront before touching storage or SAF streams
        foreach (var companion in descriptor.CompanionFiles)
        {
            if (companionContentUris is null
                || !companionContentUris.TryGetValue(companion.FileName, out var companionUri)
                || string.IsNullOrWhiteSpace(companionUri))
            {
                throw new ArgumentException(
                    $"Missing SAF content URI for required companion file '{companion.FileName}'.",
                    nameof(companionContentUris));
            }
        }

        ModelStagingHelper.EnsureSufficientStorage(_diskSpaceProbe, _modelsRootDirectory, descriptor, progress);

        var versionDir = ModelStagingHelper.GetVersionDirectory(_modelsRootDirectory, descriptor);
        Directory.CreateDirectory(versionDir);

        var totalExpectedBytes = descriptor.TotalRequiredBytes;
        var stagedFiles = new List<ModelStagingHelper.StagedFile>();
        var createdTempPaths = new List<string>();
        long totalBytesWritten = 0;

        try
        {
            var primaryTmp = Path.Combine(versionDir, $"{descriptor.FileName}.tmp");
            var primaryFinal = Path.Combine(versionDir, descriptor.FileName);
            createdTempPaths.Add(primaryTmp);

            await using (var primaryStream = await _safStreamSource.OpenReadAsync(contentUri, ct).ConfigureAwait(false))
            {
                var written = await ModelStagingHelper.StreamHashAndVerifyToTempAsync(
                    primaryStream,
                    primaryTmp,
                    descriptor.Sha256,
                    descriptor.Id,
                    descriptor.FileName,
                    bytesBeforeFile: totalBytesWritten,
                    totalExpectedBytes,
                    progress,
                    ct).ConfigureAwait(false);
                totalBytesWritten += written;
            }

            stagedFiles.Add(new ModelStagingHelper.StagedFile(descriptor.FileName, primaryTmp, primaryFinal, IsPrimary: true));

            foreach (var companion in descriptor.CompanionFiles)
            {
                var companionUri = companionContentUris![companion.FileName];
                var companionTmp = Path.Combine(versionDir, $"{companion.FileName}.tmp");
                var companionFinal = Path.Combine(versionDir, companion.FileName);
                createdTempPaths.Add(companionTmp);

                await using (var companionStream = await _safStreamSource.OpenReadAsync(companionUri, ct).ConfigureAwait(false))
                {
                    var written = await ModelStagingHelper.StreamHashAndVerifyToTempAsync(
                        companionStream,
                        companionTmp,
                        companion.Sha256,
                        descriptor.Id,
                        companion.FileName,
                        bytesBeforeFile: totalBytesWritten,
                        totalExpectedBytes,
                        progress,
                        ct).ConfigureAwait(false);
                    totalBytesWritten += written;
                }

                stagedFiles.Add(new ModelStagingHelper.StagedFile(companion.FileName, companionTmp, companionFinal, IsPrimary: false));
            }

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
                ImportedViaSaf: true);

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
}
