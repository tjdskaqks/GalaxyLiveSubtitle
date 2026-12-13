using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Services;

public static partial class ModelManifestParser
{
    [GeneratedRegex("^[0-9a-fA-F]{64}$")]
    private static partial Regex Sha256HexRegex();

    public static ModelsManifest Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new ManifestValidationException("Manifest JSON cannot be null or empty.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new ManifestValidationException($"Invalid manifest JSON syntax: {ex.Message}", ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new ManifestValidationException("Manifest root must be a JSON object.");
            }

            var schemaVersion = GetRequiredString(root, "schemaVersion", "manifest");
            var updatedAt = ParseUpdatedAt(root);
            var catalogUrl = GetOptionalString(root, "catalogUrl");
            if (!string.IsNullOrWhiteSpace(catalogUrl))
            {
                ValidateHttpsUrl(catalogUrl, "manifest.catalogUrl");
            }

            if (!root.TryGetProperty("models", out var modelsElement) || modelsElement.ValueKind != JsonValueKind.Array)
            {
                throw new ManifestValidationException("Manifest must contain a 'models' array.");
            }

            var models = new List<ModelDescriptor>();
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var index = 0;
            foreach (var item in modelsElement.EnumerateArray())
            {
                var context = $"models[{index}]";
                if (item.ValueKind != JsonValueKind.Object)
                {
                    throw new ManifestValidationException($"{context} must be a JSON object.");
                }

                var descriptor = ParseModel(item, context);
                if (!seenIds.Add(descriptor.Id))
                {
                    throw new ManifestValidationException($"Duplicate model id '{descriptor.Id}' detected in manifest.");
                }

                models.Add(descriptor);
                index++;
            }

            if (models.Count == 0)
            {
                throw new ManifestValidationException("Manifest 'models' array must not be empty.");
            }

            return new ModelsManifest(schemaVersion, updatedAt, catalogUrl, models);
        }
    }

    private static ModelDescriptor ParseModel(JsonElement element, string context)
    {
        var id = GetRequiredString(element, "id", context);
        ValidateSafePathSegment(id, $"{context}.id");

        var displayName = GetOptionalString(element, "displayName")
            ?? GetOptionalString(element, "name")
            ?? id;

        var categoryRaw = GetRequiredString(element, "category", context);
        var category = ParseStrictEnum<ModelCategory>(categoryRaw, $"{context}.category");

        var engineRaw = GetRequiredString(element, "engineType", context);
        var engineType = ParseStrictEnum<ModelEngineType>(engineRaw, $"{context}.engineType");

        var version = GetRequiredString(element, "version", context);
        ValidateSafePathSegment(version, $"{context}.version");

        var fileName = GetRequiredString(element, "fileName", context);
        ValidateSafeFileName(fileName, $"{context}.fileName");

        var downloadUrl = GetRequiredString(element, "downloadUrl", context);
        ValidateHttpsUrl(downloadUrl, $"{context}.downloadUrl");

        var fileSizeBytes = GetRequiredPositiveInt64(element, "fileSizeBytes", "sizeBytes", context);
        var sha256 = ValidateAndNormalizeSha256(GetRequiredString(element, "sha256", context), $"{context}.sha256");

        var promptTemplate = GetOptionalString(element, "promptTemplate");
        var recommendedGpuLayerCount = GetOptionalNonNegativeInt32(element, "recommendedGpuLayerCount", context);

        if (category == ModelCategory.Mt && engineType == ModelEngineType.LlamaCpp)
        {
            if (string.IsNullOrWhiteSpace(promptTemplate) || !promptTemplate.Contains("{source_text}", StringComparison.Ordinal))
            {
                throw new ManifestValidationException(
                    $"{context} (MT/LlamaCpp) must define a non-empty 'promptTemplate' containing '{{source_text}}'.");
            }
        }

        var companions = ParseCompanionFiles(element, fileName, context);

        return new ModelDescriptor(
            Id: id,
            DisplayName: displayName,
            Category: category,
            EngineType: engineType,
            Version: version,
            DownloadUrl: downloadUrl,
            FileName: fileName,
            FileSizeBytes: fileSizeBytes,
            Sha256: sha256,
            PromptTemplate: promptTemplate,
            RecommendedGpuLayerCount: recommendedGpuLayerCount,
            CompanionFiles: companions);
    }

    private static List<CompanionFileDescriptor> ParseCompanionFiles(
        JsonElement modelElement,
        string primaryFileName,
        string modelContext)
    {
        var result = new List<CompanionFileDescriptor>();
        if (!modelElement.TryGetProperty("companionFiles", out var companionsElement)
            || companionsElement.ValueKind == JsonValueKind.Null)
        {
            return result;
        }

        if (companionsElement.ValueKind != JsonValueKind.Array)
        {
            throw new ManifestValidationException($"{modelContext}.companionFiles must be a JSON array.");
        }

        var seenFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { primaryFileName };
        var idx = 0;
        foreach (var item in companionsElement.EnumerateArray())
        {
            var ctx = $"{modelContext}.companionFiles[{idx}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new ManifestValidationException($"{ctx} must be a JSON object.");
            }

            var fileName = GetRequiredString(item, "fileName", ctx);
            ValidateSafeFileName(fileName, $"{ctx}.fileName");
            if (!seenFileNames.Add(fileName))
            {
                throw new ManifestValidationException($"Duplicate file name '{fileName}' in {ctx}.");
            }

            var downloadUrl = GetRequiredString(item, "downloadUrl", ctx);
            ValidateHttpsUrl(downloadUrl, $"{ctx}.downloadUrl");

            var sizeBytes = GetRequiredPositiveInt64(item, "fileSizeBytes", "sizeBytes", ctx);
            var sha256 = ValidateAndNormalizeSha256(GetRequiredString(item, "sha256", ctx), $"{ctx}.sha256");

            result.Add(new CompanionFileDescriptor(fileName, downloadUrl, sizeBytes, sha256));
            idx++;
        }

        return result;
    }

    private static DateTimeOffset ParseUpdatedAt(JsonElement root)
    {
        if (!root.TryGetProperty("updatedAt", out var prop) || prop.ValueKind == JsonValueKind.Null)
        {
            return DateTimeOffset.UtcNow;
        }

        if (prop.ValueKind != JsonValueKind.String
            || !DateTimeOffset.TryParse(prop.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
        {
            throw new ManifestValidationException("Manifest 'updatedAt' must be a valid ISO-8601 timestamp.");
        }

        return parsed;
    }

    private static string GetRequiredString(JsonElement element, string propertyName, string context)
    {
        if (!element.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            throw new ManifestValidationException($"Missing required string property '{propertyName}' in {context}.");
        }

        var value = prop.GetString();
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ManifestValidationException($"Property '{propertyName}' in {context} must not be empty.");
        }

        return value;
    }

    private static string? GetOptionalString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var prop) || prop.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (prop.ValueKind != JsonValueKind.String)
        {
            throw new ManifestValidationException($"Property '{propertyName}' must be a string.");
        }

        var value = prop.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static long GetRequiredPositiveInt64(
        JsonElement element,
        string primaryProperty,
        string fallbackProperty,
        string context)
    {
        JsonElement prop;
        if (!element.TryGetProperty(primaryProperty, out prop)
            && !element.TryGetProperty(fallbackProperty, out prop))
        {
            throw new ManifestValidationException(
                $"Missing required positive integer property '{primaryProperty}' (or '{fallbackProperty}') in {context}.");
        }

        if (prop.ValueKind != JsonValueKind.Number || !prop.TryGetInt64(out var value) || value <= 0)
        {
            throw new ManifestValidationException(
                $"Property '{primaryProperty}' in {context} must be a positive 64-bit integer.");
        }

        return value;
    }

    private static int GetOptionalNonNegativeInt32(JsonElement element, string propertyName, string context)
    {
        if (!element.TryGetProperty(propertyName, out var prop) || prop.ValueKind == JsonValueKind.Null)
        {
            return 0;
        }

        if (prop.ValueKind != JsonValueKind.Number || !prop.TryGetInt32(out var value) || value < 0)
        {
            throw new ManifestValidationException(
                $"Property '{propertyName}' in {context} must be a non-negative integer.");
        }

        return value;
    }

    private static TEnum ParseStrictEnum<TEnum>(string rawValue, string fieldName) where TEnum : struct, Enum
    {
        if (long.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
            || !Enum.TryParse<TEnum>(rawValue, ignoreCase: true, out var parsed)
            || !Enum.IsDefined(parsed))
        {
            throw new ManifestValidationException($"Invalid enum value '{rawValue}' for '{fieldName}'.");
        }

        return parsed;
    }

    private static void ValidateHttpsUrl(string url, string fieldName)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new ManifestValidationException($"'{fieldName}' must be a valid https:// URI. Got '{url}'.");
        }
    }

    private static string ValidateAndNormalizeSha256(string sha256, string fieldName)
    {
        if (!Sha256HexRegex().IsMatch(sha256))
        {
            throw new ManifestValidationException($"'{fieldName}' must be a 64-character hexadecimal SHA-256 hash.");
        }

        return sha256.ToLowerInvariant();
    }

    private static void ValidateSafePathSegment(string value, string fieldName)
    {
        if (value is "." or ".."
            || value.Contains('/')
            || value.Contains('\\')
            || value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ManifestValidationException($"'{fieldName}' contains invalid path characters: '{value}'.");
        }
    }

    private static void ValidateSafeFileName(string value, string fieldName)
    {
        ValidateSafePathSegment(value, fieldName);
        if (!string.Equals(Path.GetFileName(value), value, StringComparison.Ordinal))
        {
            throw new ManifestValidationException($"'{fieldName}' must be a bare file name without directory traversal.");
        }
    }
}
