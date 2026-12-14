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
        var fullPath = Path.GetFullPath(directoryPath);
        var root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new DirectoryNotFoundException($"Could not determine drive root for '{directoryPath}'.");
        }

        var drive = new DriveInfo(root);
        return drive.AvailableFreeSpace;
    }
}

public interface ISafStreamSource
{
    Task<Stream> OpenReadAsync(string contentUri, CancellationToken ct = default);
}
