using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Services;

public sealed record SafMatchedModel(
    ModelDescriptor Descriptor,
    string PrimaryUri,
    IReadOnlyDictionary<string, string> CompanionUris);

public sealed record SafIncompleteModel(
    ModelDescriptor Descriptor,
    IReadOnlyList<string> MissingFileNames);

public sealed record SafFolderMatchResult(
    IReadOnlyList<SafMatchedModel> MatchedModels,
    IReadOnlyList<SafIncompleteModel> IncompleteModels);

public sealed record SafExportFileEntry(
    string FileName,
    string SourcePath,
    long SizeBytes,
    string ModelId);

public sealed record SafExportPlan(
    IReadOnlyList<SafExportFileEntry> Files,
    long TotalBytes,
    int ModelCount,
    IReadOnlyList<string> MissingSourceFiles);

/// <summary>
/// Pure helper coordinating Samsung Knox Secure Folder & local SAF batch model transfers:
/// - Matches all importable catalog models (primary + companion files) from a picked SAF folder tree.
/// - Builds a deduplicated file export plan from locally installed models to move into Secure Folder.
/// </summary>
public static class SafTransferCoordinator
{
    public static SafFolderMatchResult MatchImportableModels(
        IReadOnlyList<ModelDescriptor> catalogModels,
        IReadOnlyDictionary<string, string> folderFilesByName)
    {
        ArgumentNullException.ThrowIfNull(catalogModels);
        ArgumentNullException.ThrowIfNull(folderFilesByName);

        var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in folderFilesByName)
        {
            if (!string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
            {
                lookup[pair.Key.Trim()] = pair.Value;
            }
        }

        var matched = new List<SafMatchedModel>();
        var incomplete = new List<SafIncompleteModel>();

        foreach (var descriptor in catalogModels)
        {
            if (!lookup.TryGetValue(descriptor.FileName, out var primaryUri))
            {
                continue;
            }

            if (descriptor.CompanionFiles.Count == 0)
            {
                matched.Add(new SafMatchedModel(descriptor, primaryUri, new Dictionary<string, string>()));
                continue;
            }

            var companionUris = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var missingCompanions = new List<string>();
            foreach (var companion in descriptor.CompanionFiles)
            {
                if (lookup.TryGetValue(companion.FileName, out var compUri))
                {
                    companionUris[companion.FileName] = compUri;
                }
                else
                {
                    missingCompanions.Add(companion.FileName);
                }
            }

            if (missingCompanions.Count == 0)
            {
                matched.Add(new SafMatchedModel(descriptor, primaryUri, companionUris));
            }
            else
            {
                incomplete.Add(new SafIncompleteModel(descriptor, missingCompanions));
            }
        }

        return new SafFolderMatchResult(matched, incomplete);
    }

    public static SafExportPlan BuildExportPlan(
        IReadOnlyList<InstalledModelRecord> installedModels,
        Func<string, bool>? fileExists = null,
        Func<string, long>? getFileSize = null)
    {
        ArgumentNullException.ThrowIfNull(installedModels);

        var existsCheck = fileExists ?? File.Exists;
        var sizeResolver = getFileSize ?? (static p => new FileInfo(p).Length);

        var files = new List<SafExportFileEntry>();
        var seenFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var missingSources = new List<string>();
        var exportedModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;

        foreach (var record in installedModels)
        {
            var modelHasExportedFile = false;

            if (!string.IsNullOrWhiteSpace(record.PrimaryFilePath))
            {
                var primaryName = Path.GetFileName(record.PrimaryFilePath);
                if (!existsCheck(record.PrimaryFilePath))
                {
                    missingSources.Add(record.PrimaryFilePath);
                }
                else if (seenFileNames.Add(primaryName))
                {
                    var size = Math.Max(0L, sizeResolver(record.PrimaryFilePath));
                    files.Add(new SafExportFileEntry(primaryName, record.PrimaryFilePath, size, record.ModelId));
                    totalBytes += size;
                    modelHasExportedFile = true;
                }
                else
                {
                    modelHasExportedFile = true;
                }
            }

            foreach (var pair in record.CompanionFilePaths)
            {
                var companionPath = pair.Value;
                if (string.IsNullOrWhiteSpace(companionPath))
                {
                    continue;
                }

                var companionName = string.IsNullOrWhiteSpace(pair.Key)
                    ? Path.GetFileName(companionPath)
                    : pair.Key;

                if (!existsCheck(companionPath))
                {
                    missingSources.Add(companionPath);
                }
                else if (seenFileNames.Add(companionName))
                {
                    var size = Math.Max(0L, sizeResolver(companionPath));
                    files.Add(new SafExportFileEntry(companionName, companionPath, size, record.ModelId));
                    totalBytes += size;
                    modelHasExportedFile = true;
                }
                else
                {
                    modelHasExportedFile = true;
                }
            }

            if (modelHasExportedFile)
            {
                exportedModels.Add(record.ModelId);
            }
        }

        return new SafExportPlan(files, totalBytes, exportedModels.Count, missingSources);
    }
}
