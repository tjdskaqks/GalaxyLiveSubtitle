namespace GalaxyLiveSubtitle.Core.Models;

public enum ModelCategory
{
    Vad,
    Stt,
    Mt,
    Omni
}

public static class ModelCategoryExtensions
{
    public static bool SupportsVad(this ModelCategory category) => category == ModelCategory.Vad;

    public static bool SupportsStt(this ModelCategory category) => category is ModelCategory.Stt or ModelCategory.Omni;

    public static bool SupportsTranslation(this ModelCategory category) => category is ModelCategory.Mt or ModelCategory.Omni;

    public static bool IsValidForRole(this ModelCategory category, ModelCategory targetSlot) => targetSlot switch
    {
        ModelCategory.Vad => category.SupportsVad(),
        ModelCategory.Stt => category.SupportsStt(),
        ModelCategory.Mt => category.SupportsTranslation(),
        _ => category == targetSlot
    };
}

public enum ModelEngineType
{
    SherpaOnnx,
    LlamaCpp
}

public enum DownloadPhase
{
    CheckingStorage,
    Downloading,
    VerifyingHash,
    MovingAtomically,
    Completed
}

public sealed record CompanionFileDescriptor(
    string FileName,
    string DownloadUrl,
    long FileSizeBytes,
    string Sha256);

public sealed record ModelDescriptor(
    string Id,
    string DisplayName,
    ModelCategory Category,
    ModelEngineType EngineType,
    string Version,
    string DownloadUrl,
    string FileName,
    long FileSizeBytes,
    string Sha256,
    string? PromptTemplate = null,
    int RecommendedGpuLayerCount = 0,
    IReadOnlyList<CompanionFileDescriptor>? CompanionFiles = null,
    string? Description = null,
    bool IsDefault = false,
    int MinRamMb = 0,
    IReadOnlyList<string>? SupportedLanguages = null)
{
    public IReadOnlyList<CompanionFileDescriptor> CompanionFiles { get; init; } = CompanionFiles ?? [];

    public IReadOnlyList<string> SupportedLanguages { get; init; } = SupportedLanguages ?? [];

    public long TotalRequiredBytes => checked(FileSizeBytes + CompanionFiles.Sum(static c => c.FileSizeBytes));
}

public sealed record ModelsManifest(
    string SchemaVersion,
    DateTimeOffset UpdatedAt,
    string? CatalogUrl,
    IReadOnlyList<ModelDescriptor> Models);

public sealed record InstalledModelRecord(
    string ModelId,
    ModelCategory Category,
    ModelEngineType EngineType,
    string Version,
    string PrimaryFilePath,
    IReadOnlyDictionary<string, string> CompanionFilePaths,
    DateTimeOffset InstalledAtUtc,
    long TotalSizeBytes,
    bool ImportedViaSaf);

public sealed record DownloadProgress(
    string ModelId,
    string FileName,
    long BytesReceived,
    long TotalBytes,
    double Percentage,
    DownloadPhase Phase);

public sealed class ManifestValidationException : Exception
{
    public ManifestValidationException(string message) : base(message) { }

    public ManifestValidationException(string message, Exception innerException) : base(message, innerException) { }
}

public sealed class InsufficientStorageException : IOException
{
    public long RequiredBytes { get; }
    public long AvailableBytes { get; }
    public string DirectoryPath { get; }

    public InsufficientStorageException(string directoryPath, long requiredBytes, long availableBytes)
        : base($"Insufficient storage in '{directoryPath}'. Required: {requiredBytes} bytes, available: {availableBytes} bytes.")
    {
        DirectoryPath = directoryPath;
        RequiredBytes = requiredBytes;
        AvailableBytes = availableBytes;
    }
}

public sealed class ModelIntegrityException : IOException
{
    public string FileName { get; }
    public string ExpectedSha256 { get; }
    public string ActualSha256 { get; }

    public ModelIntegrityException(string fileName, string expectedSha256, string actualSha256)
        : base($"SHA-256 verification failed for '{fileName}'. Expected '{expectedSha256}', got '{actualSha256}'.")
    {
        FileName = fileName;
        ExpectedSha256 = expectedSha256;
        ActualSha256 = actualSha256;
    }
}
