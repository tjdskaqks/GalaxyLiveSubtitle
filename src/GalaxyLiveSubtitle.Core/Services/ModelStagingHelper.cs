using System.Buffers;
using System.Security.Cryptography;
using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Services;

internal static class ModelStagingHelper
{
    public const int StreamBufferSizeBytes = 81920; // 80 KB
    public const double StorageSafetyMarginMultiplier = 1.1;

    public readonly record struct StagedFile(string FileName, string TempPath, string FinalPath, bool IsPrimary);

    public static void EnsureSufficientStorage(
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

    public static string GetVersionDirectory(string modelsRootDirectory, ModelDescriptor descriptor)
        => Path.Combine(
            modelsRootDirectory,
            descriptor.Category.ToString().ToLowerInvariant(),
            descriptor.Id,
            descriptor.Version);

    public static async Task<long> StreamHashAndVerifyToTempAsync(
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
        var buffer = ArrayPool<byte>.Shared.Rent(StreamBufferSizeBytes);
        long fileBytesWritten = 0;

        try
        {
            await using (var destination = new FileStream(
                tempPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                StreamBufferSizeBytes,
                useAsync: true))
            {
                int bytesRead;
                while ((bytesRead = await sourceStream.ReadAsync(buffer.AsMemory(0, StreamBufferSizeBytes), ct).ConfigureAwait(false)) > 0)
                {
                    hasher.AppendData(buffer, 0, bytesRead);
                    await destination.WriteAsync(buffer.AsMemory(0, bytesRead), ct).ConfigureAwait(false);
                    fileBytesWritten += bytesRead;

                    var cumulative = bytesBeforeFile + fileBytesWritten;
                    var percentage = totalExpectedBytes > 0
                        ? Math.Clamp(cumulative * 100.0 / totalExpectedBytes, 0.0, 99.9)
                        : 0.0;

                    progress?.Report(new DownloadProgress(
                        modelId,
                        fileName,
                        BytesReceived: cumulative,
                        TotalBytes: totalExpectedBytes,
                        Percentage: percentage,
                        Phase: DownloadPhase.Downloading));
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

            var actualSha256 = Convert.ToHexStringLower(hasher.GetHashAndReset());
            var normalizedExpected = expectedSha256.ToLowerInvariant();
            if (!string.Equals(actualSha256, normalizedExpected, StringComparison.Ordinal))
            {
                throw new ModelIntegrityException(fileName, normalizedExpected, actualSha256);
            }

            return fileBytesWritten;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static void MoveStagedFilesAtomically(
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
            File.Move(file.TempPath, file.FinalPath, overwrite: true);
        }
    }

    public static void CleanupTempFiles(IEnumerable<string> tempPaths)
    {
        foreach (var path in tempPaths)
        {
            if (File.Exists(path))
            {
                try
                {
                    File.Delete(path);
                }
                catch (IOException)
                {
                    // Best-effort cleanup of temp file.
                }
            }
        }
    }
}
