using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Ui;

public enum ModelInstallStatus
{
    NotInstalled = 0,
    Downloading,
    Installed,
    Active
}

public sealed record ActiveModelSelection(
    string? ActiveVadModelId,
    string? ActiveSttModelId,
    string? ActiveTranslationModelId)
{
    public static ActiveModelSelection Empty { get; } = new(null, null, null);
}

public sealed record ModelCardViewState(
    ModelDescriptor Descriptor,
    InstalledModelRecord? InstalledRecord,
    ModelInstallStatus Status,
    DownloadProgress? ActiveProgress,
    bool CanDownload,
    bool CanImportSaf,
    bool CanActivateHotSwap,
    bool CanDelete)
{
    public bool RequiresCompanionFiles => Descriptor.CompanionFiles.Count > 0;

    public string StatusBadgeText => Status switch
    {
        ModelInstallStatus.Active => "활성 모델",
        ModelInstallStatus.Installed => "설치됨",
        ModelInstallStatus.Downloading => "다운로드 중",
        _ => "미설치"
    };
}

public static class ModelCatalogPresenter
{
    public static IReadOnlyList<ModelCardViewState> BuildCards(
        IReadOnlyList<ModelDescriptor> catalogModels,
        IReadOnlyList<InstalledModelRecord> installedModels,
        ActiveModelSelection activeSelection,
        IReadOnlyDictionary<string, DownloadProgress>? activeDownloads = null,
        bool isPipelineRunning = false)
    {
        ArgumentNullException.ThrowIfNull(catalogModels);
        ArgumentNullException.ThrowIfNull(installedModels);
        ArgumentNullException.ThrowIfNull(activeSelection);

        var installedByModelId = installedModels
            .GroupBy(static r => r.ModelId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                static g => g.Key,
                static g => g.OrderByDescending(static r => r.InstalledAtUtc).ToList(),
                StringComparer.OrdinalIgnoreCase);

        var orderedCatalog = catalogModels
            .Select(static (descriptor, index) => (Descriptor: descriptor, Index: index))
            .OrderBy(static x => GetCategorySortOrder(x.Descriptor.Category))
            .ThenBy(static x => x.Index)
            .Select(static x => x.Descriptor);

        var cards = new List<ModelCardViewState>(catalogModels.Count);
        foreach (var descriptor in orderedCatalog)
        {
            InstalledModelRecord? installed = null;
            if (installedByModelId.TryGetValue(descriptor.Id, out var candidates) && candidates.Count > 0)
            {
                installed = candidates.FirstOrDefault(r =>
                                string.Equals(r.Version, descriptor.Version, StringComparison.OrdinalIgnoreCase))
                            ?? candidates[0];
            }

            DownloadProgress? inFlightProgress = null;
            if (activeDownloads is not null
                && activeDownloads.TryGetValue(descriptor.Id, out var progress)
                && progress.Phase != DownloadPhase.Completed)
            {
                inFlightProgress = progress;
            }

            var isDownloading = inFlightProgress is not null;
            var isActive = installed is not null && IsActiveInCategory(descriptor, activeSelection);

            var status = isDownloading
                ? ModelInstallStatus.Downloading
                : isActive
                    ? ModelInstallStatus.Active
                    : installed is not null
                        ? ModelInstallStatus.Installed
                        : ModelInstallStatus.NotInstalled;

            var hasMatchingCatalogVersion = installed is not null
                && string.Equals(installed.Version, descriptor.Version, StringComparison.OrdinalIgnoreCase);

            var canAcquire = !isDownloading && !isActive && !hasMatchingCatalogVersion;
            var canActivateHotSwap = status == ModelInstallStatus.Installed;
            var canDelete = status == ModelInstallStatus.Installed
                            || (status == ModelInstallStatus.Active && !isPipelineRunning);

            cards.Add(new ModelCardViewState(
                Descriptor: descriptor,
                InstalledRecord: installed,
                Status: status,
                ActiveProgress: inFlightProgress,
                CanDownload: canAcquire,
                CanImportSaf: canAcquire,
                CanActivateHotSwap: canActivateHotSwap,
                CanDelete: canDelete));
        }

        return cards;
    }

    public static bool HasRequiredModelsInstalled(
        IReadOnlyList<InstalledModelRecord> installedModels,
        bool requireTranslationModel = true)
    {
        ArgumentNullException.ThrowIfNull(installedModels);

        var hasVad = installedModels.Any(static m => m.Category.SupportsVad());
        var hasStt = installedModels.Any(static m => m.Category.SupportsStt());
        if (!requireTranslationModel)
        {
            return hasVad && hasStt;
        }

        var hasMt = installedModels.Any(static m => m.Category.SupportsTranslation());
        return hasVad && hasStt && hasMt;
    }

    public static IReadOnlyList<ModelCardViewState> FilterByCategory(
        IReadOnlyList<ModelCardViewState> cards,
        ModelCategory? category)
    {
        ArgumentNullException.ThrowIfNull(cards);
        return category is null
            ? cards
            : cards.Where(c => c.Descriptor.Category == category.Value).ToList();
    }

    public static long CalculateInstalledTotalBytes(IReadOnlyList<InstalledModelRecord> installedModels)
    {
        ArgumentNullException.ThrowIfNull(installedModels);
        long total = 0;
        foreach (var record in installedModels)
        {
            total += Math.Max(0, record.TotalSizeBytes);
        }

        return total;
    }

    private static bool IsActiveInCategory(ModelDescriptor descriptor, ActiveModelSelection active)
    {
        var category = descriptor.Category;
        return (category.SupportsVad() && string.Equals(active.ActiveVadModelId, descriptor.Id, StringComparison.OrdinalIgnoreCase))
               || (category.SupportsStt() && string.Equals(active.ActiveSttModelId, descriptor.Id, StringComparison.OrdinalIgnoreCase))
               || (category.SupportsTranslation() && string.Equals(active.ActiveTranslationModelId, descriptor.Id, StringComparison.OrdinalIgnoreCase));
    }

    private static int GetCategorySortOrder(ModelCategory category) => category switch
    {
        ModelCategory.Vad => 0,
        ModelCategory.Stt => 1,
        ModelCategory.Mt => 2,
        ModelCategory.Omni => 3,
        _ => 99
    };
}
