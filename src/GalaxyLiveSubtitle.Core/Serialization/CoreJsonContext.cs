using System.Text.Json.Serialization;
using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Serialization;

internal sealed class ManifestDto
{
    public string? SchemaVersion { get; set; }
    public string? UpdatedAt { get; set; }
    public string? CatalogUrl { get; set; }
    public List<ManifestModelDto?>? Models { get; set; }
}

internal sealed class ManifestModelDto
{
    public string? Id { get; set; }
    public string? DisplayName { get; set; }
    public string? Name { get; set; }
    public string? Category { get; set; }
    public string? EngineType { get; set; }
    public string? Version { get; set; }
    public string? DownloadUrl { get; set; }
    public string? FileName { get; set; }
    public long? FileSizeBytes { get; set; }
    public long? SizeBytes { get; set; }
    public string? Sha256 { get; set; }
    public string? PromptTemplate { get; set; }
    public int? RecommendedGpuLayerCount { get; set; }
    public bool? IsDefault { get; set; }
    public int? MinRamMb { get; set; }
    public string? Description { get; set; }
    public List<string>? SupportedLanguages { get; set; }
    public List<ManifestCompanionDto?>? CompanionFiles { get; set; }
}

internal sealed class ManifestCompanionDto
{
    public string? FileName { get; set; }
    public string? DownloadUrl { get; set; }
    public long? FileSizeBytes { get; set; }
    public long? SizeBytes { get; set; }
    public string? Sha256 { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(ManifestDto))]
[JsonSerializable(typeof(List<InstalledModelRecord>))]
internal sealed partial class CoreJsonContext : JsonSerializerContext;
