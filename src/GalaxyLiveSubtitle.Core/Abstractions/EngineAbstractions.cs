using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Abstractions;

public sealed record SttTranscriptionResult(
    string RawText,
    string? DetectedLanguageTag);

public interface IVadEngine : IDisposable
{
    string ModelId { get; }
    bool IsSpeechDetected(ReadOnlySpan<float> samples16kMono);
    void Reset();
}

public interface ISttEngine : IDisposable
{
    string ModelId { get; }
    Task<SttTranscriptionResult> TranscribeAsync(ReadOnlyMemory<float> samples16kMono, CancellationToken ct = default);

    Task<SttTranscriptionResult> TranscribeAsync(
        ReadOnlyMemory<float> samples16kMono,
        string? languageHint,
        CancellationToken ct = default)
        => TranscribeAsync(samples16kMono, ct);
}

public interface ITranslationEngine : IDisposable
{
    string ModelId { get; }
    Task<string> TranslateAsync(string prompt, CancellationToken ct = default);
}

public interface IStreamingTranslationEngine : ITranslationEngine
{
    IAsyncEnumerable<string> TranslateStreamingAsync(
        string systemPrefix,
        string userTurnPrompt,
        CancellationToken ct = default);
}

public interface IEngineFactory
{
    Task<IVadEngine> CreateVadEngineAsync(InstalledModelRecord model, ModelDescriptor descriptor, CancellationToken ct = default);
    Task<ISttEngine> CreateSttEngineAsync(InstalledModelRecord model, ModelDescriptor descriptor, CancellationToken ct = default);
    Task<ITranslationEngine> CreateTranslationEngineAsync(InstalledModelRecord model, ModelDescriptor descriptor, CancellationToken ct = default);
}

public interface IPipelineExecutionGate
{
    Task PauseAndDrainAsync(CancellationToken ct = default);
    void Resume();
}

public interface IDiskSpaceProbe
{
    long GetAvailableFreeSpaceBytes(string directoryPath);
}

public sealed class FileSystemDiskSpaceProbe : IDiskSpaceProbe
{
    public long GetAvailableFreeSpaceBytes(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        var target = ResolveDriveProbeTarget(directoryPath, OperatingSystem.IsWindows(), Directory.Exists);
        var drive = new DriveInfo(target);
        return drive.AvailableFreeSpace;
    }

    public static string ResolveDriveProbeTarget(
        string directoryPath,
        bool isWindows,
        Func<string, bool> directoryExists)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentNullException.ThrowIfNull(directoryExists);

        if (isWindows)
        {
            var fullPath = Path.IsPathRooted(directoryPath) && directoryPath.Length >= 2 && directoryPath[1] == ':'
                ? directoryPath
                : Path.GetFullPath(directoryPath);
            var root = Path.GetPathRoot(fullPath);
            if (string.IsNullOrWhiteSpace(root))
            {
                throw new DirectoryNotFoundException($"Could not determine drive root for '{directoryPath}'.");
            }

            return root;
        }

        // On Unix / Android, Path.GetPathRoot("/data/user/0/...") returns "/" (read-only rootfs = 0 bytes free).
        // Walk up to the nearest existing directory so statvfs probes the actual /data mount instead of "/".
        var normalized = directoryPath.Replace('\\', '/');
        if (normalized.Length > 1)
        {
            normalized = normalized.TrimEnd('/');
        }

        var candidate = normalized;
        while (!string.IsNullOrEmpty(candidate))
        {
            if (directoryExists(candidate))
            {
                return candidate;
            }

            if (candidate == "/")
            {
                break;
            }

            var lastSlash = candidate.LastIndexOf('/');
            if (lastSlash < 0)
            {
                break;
            }

            candidate = lastSlash == 0 ? "/" : candidate[..lastSlash];
        }

        return "/";
    }
}

public interface ISafStreamSource
{
    Task<Stream> OpenReadAsync(string contentUri, CancellationToken ct = default);
}
