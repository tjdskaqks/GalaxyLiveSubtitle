using System.Buffers;
using System.Globalization;
using System.Text.Json;
using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Serialization;

namespace GalaxyLiveSubtitle.Core.Services;

public static class ModelManifestParser
{
    public static ModelsManifest Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ManifestValidationException("Manifest JSON cannot be null or empty.");

        ManifestDto? dto;
        try { dto = JsonSerializer.Deserialize(json, CoreJsonContext.Default.ManifestDto); }
        catch (JsonException ex) { throw new ManifestValidationException($"Invalid manifest JSON syntax: {ex.Message}", ex); }

        if (dto is null)
            throw new ManifestValidationException("Manifest root must be a JSON object.");

        var schemaVersion = RequireNonEmpty(dto.SchemaVersion, "schemaVersion", "manifest");
        var updatedAt = ParseUpdatedAt(dto.UpdatedAt);
        var catalogUrl = string.IsNullOrWhiteSpace(dto.CatalogUrl) ? null : dto.CatalogUrl;
        if (catalogUrl is not null)
            ValidateHttpsUrl(catalogUrl, "manifest.catalogUrl");

        if (dto.Models is null || dto.Models.Count == 0)
            throw new ManifestValidationException("Manifest must contain a non-empty 'models' array.");

        var models = new List<ModelDescriptor>(dto.Models.Count);
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < dto.Models.Count; i++)
        {
            var ctx = $"models[{i}]";
            var item = dto.Models[i] ?? throw new ManifestValidationException($"{ctx} must be a JSON object.");
            var descriptor = MapAndValidateModel(item, ctx);
            if (!seenIds.Add(descriptor.Id))
                throw new ManifestValidationException($"Duplicate model id '{descriptor.Id}' detected in manifest.");
            models.Add(descriptor);
        }

        return new ModelsManifest(schemaVersion, updatedAt, catalogUrl, models);
    }

    internal static void ValidateHttpsUrl(string url, string fieldName)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            throw new ManifestValidationException($"'{fieldName}' must be a valid https:// URI. Got '{url}'.");
    }

    private static ModelDescriptor MapAndValidateModel(ManifestModelDto dto, string ctx)
    {
        var id = ValidateSafePathSegment(RequireNonEmpty(dto.Id, "id", ctx), $"{ctx}.id");
        var displayName = !string.IsNullOrWhiteSpace(dto.DisplayName) ? dto.DisplayName
            : !string.IsNullOrWhiteSpace(dto.Name) ? dto.Name : id;

        var category = ParseStrictEnum<ModelCategory>(RequireNonEmpty(dto.Category, "category", ctx), $"{ctx}.category");
        var engineType = ParseStrictEnum<ModelEngineType>(RequireNonEmpty(dto.EngineType, "engineType", ctx), $"{ctx}.engineType");
        var version = ValidateSafePathSegment(RequireNonEmpty(dto.Version, "version", ctx), $"{ctx}.version");
        var fileName = ValidateSafeFileName(RequireNonEmpty(dto.FileName, "fileName", ctx), $"{ctx}.fileName");
        var downloadUrl = RequireNonEmpty(dto.DownloadUrl, "downloadUrl", ctx);
        ValidateHttpsUrl(downloadUrl, $"{ctx}.downloadUrl");

        var sizeBytes = RequirePositiveSize(dto.FileSizeBytes ?? dto.SizeBytes, ctx);
        var sha256 = ValidateAndNormalizeSha256(RequireNonEmpty(dto.Sha256, "sha256", ctx), $"{ctx}.sha256");
        var promptTemplate = string.IsNullOrWhiteSpace(dto.PromptTemplate) ? null : dto.PromptTemplate;
        var gpuLayers = dto.RecommendedGpuLayerCount ?? 0;
        if (gpuLayers < 0)
            throw new ManifestValidationException($"Property 'recommendedGpuLayerCount' in {ctx} must be a non-negative integer.");

        if (category == ModelCategory.Mt && engineType == ModelEngineType.LlamaCpp
            && (promptTemplate is null || !promptTemplate.Contains("{source_text}", StringComparison.Ordinal)))
            throw new ManifestValidationException($"{ctx} (MT/LlamaCpp) must define a non-empty 'promptTemplate' containing '{{source_text}}'.");

        var description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
        var isDefault = dto.IsDefault ?? false;
        var minRamMb = Math.Max(0, dto.MinRamMb ?? 0);
        IReadOnlyList<string> supportedLanguages = dto.SupportedLanguages is { Count: > 0 }
            ? dto.SupportedLanguages
                .Where(static s => !string.IsNullOrWhiteSpace(s))
                .Select(static s => s.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray()
            : [];

        return new ModelDescriptor(
            id, displayName, category, engineType, version,
            downloadUrl, fileName, sizeBytes, sha256,
            promptTemplate, gpuLayers, MapAndValidateCompanions(dto.CompanionFiles, fileName, ctx),
            description, isDefault, minRamMb, supportedLanguages);
    }

    private static List<CompanionFileDescriptor> MapAndValidateCompanions(
        List<ManifestCompanionDto?>? rawCompanions, string primaryFileName, string modelCtx)
    {
        if (rawCompanions is null || rawCompanions.Count == 0) return [];

        var result = new List<CompanionFileDescriptor>(rawCompanions.Count);
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { primaryFileName };

        for (var i = 0; i < rawCompanions.Count; i++)
        {
            var ctx = $"{modelCtx}.companionFiles[{i}]";
            var item = rawCompanions[i] ?? throw new ManifestValidationException($"{ctx} must be a JSON object.");
            var fileName = ValidateSafeFileName(RequireNonEmpty(item.FileName, "fileName", ctx), $"{ctx}.fileName");
            if (!seenNames.Add(fileName))
                throw new ManifestValidationException($"Duplicate file name '{fileName}' in {ctx}.");

            var downloadUrl = RequireNonEmpty(item.DownloadUrl, "downloadUrl", ctx);
            ValidateHttpsUrl(downloadUrl, $"{ctx}.downloadUrl");
            var sizeBytes = RequirePositiveSize(item.FileSizeBytes ?? item.SizeBytes, ctx);
            var sha256 = ValidateAndNormalizeSha256(RequireNonEmpty(item.Sha256, "sha256", ctx), $"{ctx}.sha256");
            result.Add(new CompanionFileDescriptor(fileName, downloadUrl, sizeBytes, sha256));
        }

        return result;
    }

    private static DateTimeOffset ParseUpdatedAt(string? raw)
        => raw is null ? DateTimeOffset.UtcNow
            : DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed : throw new ManifestValidationException("Manifest 'updatedAt' must be a valid ISO-8601 timestamp.");

    private static string RequireNonEmpty(string? value, string prop, string ctx)
        => string.IsNullOrWhiteSpace(value)
            ? throw new ManifestValidationException($"Missing or empty required string property '{prop}' in {ctx}.") : value;

    private static long RequirePositiveSize(long? value, string ctx)
        => value is > 0 ? value.Value
            : throw new ManifestValidationException($"Property 'fileSizeBytes' (or 'sizeBytes') in {ctx} must be a positive 64-bit integer.");

    private static TEnum ParseStrictEnum<TEnum>(string rawValue, string fieldName) where TEnum : struct, Enum
        => !long.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
           && Enum.TryParse<TEnum>(rawValue, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed : throw new ManifestValidationException($"Invalid enum value '{rawValue}' for '{fieldName}'.");

    private static string ValidateAndNormalizeSha256(string sha256, string fieldName)
    {
        Span<byte> decoded = stackalloc byte[32];
        if (sha256.Length != 64 || Convert.FromHexString(sha256, decoded, out _, out var written) != OperationStatus.Done || written != 32)
            throw new ManifestValidationException($"'{fieldName}' must be a 64-character hexadecimal SHA-256 hash.");
        return Convert.ToHexStringLower(decoded);
    }

    private static string ValidateSafePathSegment(string value, string fieldName)
        => value is "." or ".." || value.Contains('/') || value.Contains('\\') || value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            ? throw new ManifestValidationException($"'{fieldName}' contains invalid path characters: '{value}'.") : value;

    private static string ValidateSafeFileName(string value, string fieldName)
    {
        ValidateSafePathSegment(value, fieldName);
        return string.Equals(Path.GetFileName(value), value, StringComparison.Ordinal)
            ? value : throw new ManifestValidationException($"'{fieldName}' must be a bare file name without directory traversal.");
    }
}
