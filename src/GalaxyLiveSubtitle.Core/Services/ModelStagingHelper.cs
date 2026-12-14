using System.Buffers;
using System.Security.Cryptography;
using CommunityToolkit.HighPerformance.Buffers;
using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Services;

internal static class ModelStagingHelper
{
    public const int StreamBufferSizeBytes = 81920; // 80 KB
    public const double StorageSafetyMarginMultiplier = 1.1;
    public const long DownloadProgressReportIntervalMs = 100;

    private readonly record struct StagedFile(string FileName, string TempPath, string FinalPath, bool IsPrimary);

    public static async Task<InstalledModelRecord> StageAndRegisterModelAsync(
        string modelsRootDirectory,
        IDiskSpaceProbe diskSpaceProbe,
        InstalledModelRegistry registry,
        ModelDescriptor descriptor,
        Func<CancellationToken, Task<Stream>> openPrimaryStreamAsync,
        Func<CompanionFileDescriptor, CancellationToken, Task<Stream>> openCompanionStreamAsync,
        bool importedViaSaf,
        IProgress<DownloadProgress>? progress,
        CancellationToken ct)
    {
        Directory.CreateDirectory(modelsRootDirectory);
        EnsureSufficientStorage(diskSpaceProbe, modelsRootDirectory, descriptor, progress);

        var versionDir = GetVersionDirectory(modelsRootDirectory, descriptor);
        Directory.CreateDirectory(versionDir);

        var totalExpectedBytes = descriptor.TotalRequiredBytes;
        var stagedFiles = new List<StagedFile>(1 + descriptor.CompanionFiles.Count);
        var createdTempPaths = new List<string>(1 + descriptor.CompanionFiles.Count);
        long totalBytesWritten = 0;

        try
        {
            var primaryTmp = Path.Combine(versionDir, $"{descriptor.FileName}.tmp");
            var primaryFinal = Path.Combine(versionDir, descriptor.FileName);
            createdTempPaths.Add(primaryTmp);

            await using (var primaryStream = await openPrimaryStreamAsync(ct).ConfigureAwait(false))
            {
                totalBytesWritten += await StreamHashAndVerifyToTempAsync(
                    primaryStream,
                    primaryTmp,
                    descriptor.Sha256,
                    descriptor.Id,
                    descriptor.FileName,
                    bytesBeforeFile: totalBytesWritten,
                    totalExpectedBytes,
                    progress,
                    ct).ConfigureAwait(false);
            }

            stagedFiles.Add(new StagedFile(descriptor.FileName, primaryTmp, primaryFinal, IsPrimary: true));

            foreach (var companion in descriptor.CompanionFiles)
            {
                var companionTmp = Path.Combine(versionDir, $"{companion.FileName}.tmp");
                var companionFinal = Path.Combine(versionDir, companion.FileName);
                createdTempPaths.Add(companionTmp);

                await using (var companionStream = await openCompanionStreamAsync(companion, ct).ConfigureAwait(false))
                {
                    totalBytesWritten += await StreamHashAndVerifyToTempAsync(
                        companionStream,
                        companionTmp,
                        companion.Sha256,
                        descriptor.Id,
                        companion.FileName,
                        bytesBeforeFile: totalBytesWritten,
                        totalExpectedBytes,
                        progress,
                        ct).ConfigureAwait(false);
                }

                stagedFiles.Add(new StagedFile(companion.FileName, companionTmp, companionFinal, IsPrimary: false));
            }

            MoveStagedFilesAtomically(stagedFiles, descriptor.Id, totalBytesWritten, progress);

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
                ImportedViaSaf: importedViaSaf);

            await registry.UpsertAsync(record, ct).ConfigureAwait(false);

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
            foreach (var path in createdTempPaths)
            {
                AtomicFileStore.SafeDeleteFile(path);
            }

            throw;
        }
    }

    private static void EnsureSufficientStorage(
        IDiskSpaceProbe diskSpaceProbe,
        string modelsRootDirectory,
        ModelDescriptor descriptor,
        IProgress<DownloadProgress>? progress)
    {
        var totalRequired = descriptor.TotalRequiredBytes;
        progress?.Report(new DownloadProgress(
            descriptor.Id,
            descriptor.FileName,
            BytesReceived: 0,
            TotalBytes: totalRequired,
            Percentage: 0.0,
            Phase: DownloadPhase.CheckingStorage));

        var requiredWithMargin = (long)(totalRequired * StorageSafetyMarginMultiplier);
        var available = diskSpaceProbe.GetAvailableFreeSpaceBytes(modelsRootDirectory);
        if (available < requiredWithMargin)
        {
            throw new InsufficientStorageException(modelsRootDirectory, requiredWithMargin, available);
        }
    }

    private static string GetVersionDirectory(string modelsRootDirectory, ModelDescriptor descriptor)
        => Path.Combine(
            modelsRootDirectory,
            descriptor.Category.ToString().ToLowerInvariant(),
            descriptor.Id,
            descriptor.Version);

    private static async Task<long> StreamHashAndVerifyToTempAsync(
        Stream sourceStream,
        string tempPath,
        string expectedSha256,
        string modelId,
        string fileName,
        long bytesBeforeFile,
        long totalExpectedBytes,
        IProgress<DownloadProgress>? progress,
        CancellationToken ct)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var bufferOwner = MemoryOwner<byte>.Allocate(StreamBufferSizeBytes);
        var buffer = bufferOwner.Memory;
        long fileBytesWritten = 0;

        await using (var destination = new FileStream(
            tempPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            StreamBufferSizeBytes,
            useAsync: true))
        {
            var reportedFirstChunk = false;
            var lastReportedTickMs = Environment.TickCount64;
            int bytesRead;
            while ((bytesRead = await sourceStream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                var slice = buffer[..bytesRead];
                hasher.AppendData(slice.Span);
                await destination.WriteAsync(slice, ct).ConfigureAwait(false);
                fileBytesWritten += bytesRead;

                var nowTickMs = Environment.TickCount64;
                if (progress is not null && (!reportedFirstChunk || nowTickMs - lastReportedTickMs >= DownloadProgressReportIntervalMs))
                {
                    reportedFirstChunk = true;
                    lastReportedTickMs = nowTickMs;

                    var cumulative = bytesBeforeFile + fileBytesWritten;
                    var percentage = totalExpectedBytes > 0
                        ? Math.Clamp(cumulative * 100.0 / totalExpectedBytes, 0.0, 99.9)
                        : 0.0;

                    progress.Report(new DownloadProgress(
                        modelId,
                        fileName,
                        BytesReceived: cumulative,
                        TotalBytes: totalExpectedBytes,
                        Percentage: percentage,
                        Phase: DownloadPhase.Downloading));
                }
            }

            await destination.FlushAsync(ct).ConfigureAwait(false);
        }

        progress?.Report(new DownloadProgress(
            modelId,
            fileName,
            BytesReceived: bytesBeforeFile + fileBytesWritten,
            TotalBytes: totalExpectedBytes,
            Percentage: totalExpectedBytes > 0
                ? Math.Clamp((bytesBeforeFile + fileBytesWritten) * 100.0 / totalExpectedBytes, 0.0, 99.9)
                : 0.0,
            Phase: DownloadPhase.VerifyingHash));

        VerifySha256ZeroAlloc(hasher, expectedSha256, fileName);
        return fileBytesWritten;
    }

    private static void VerifySha256ZeroAlloc(IncrementalHash hasher, string expectedSha256, string fileName)
    {
        Span<byte> actualHash = stackalloc byte[32];
        hasher.GetCurrentHash(actualHash);

        Span<byte> expectedHash = stackalloc byte[32];
        var expectedValid = expectedSha256.Length == 64
            && Convert.FromHexString(expectedSha256, expectedHash, out _, out var written) == OperationStatus.Done
            && written == 32;

        if (!expectedValid || !CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
        {
            throw new ModelIntegrityException(
                fileName,
                expectedSha256.ToLowerInvariant(),
                Convert.ToHexStringLower(actualHash));
        }
    }

    private static void MoveStagedFilesAtomically(
        IReadOnlyList<StagedFile> stagedFiles,
        string modelId,
        long totalBytesWritten,
        IProgress<DownloadProgress>? progress)
    {
        progress?.Report(new DownloadProgress(
            modelId,
            stagedFiles[0].FileName,
            BytesReceived: totalBytesWritten,
            TotalBytes: totalBytesWritten,
            Percentage: 99.9,
            Phase: DownloadPhase.MovingAtomically));

        foreach (var file in stagedFiles)
        {
            AtomicFileStore.MoveFileAtomically(file.TempPath, file.FinalPath);
        }
    }
}
