using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Services;

public sealed class SafModelImporter
{
    private readonly string _modelsRootDirectory;
    private readonly ISafStreamSource _safStreamSource;
    private readonly IDiskSpaceProbe _diskSpaceProbe;
    private readonly InstalledModelRegistry _registry;

    public SafModelImporter(
        string modelsRootDirectory,
        ISafStreamSource safStreamSource,
        IDiskSpaceProbe diskSpaceProbe,
        InstalledModelRegistry registry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelsRootDirectory);
        ArgumentNullException.ThrowIfNull(safStreamSource);
        ArgumentNullException.ThrowIfNull(diskSpaceProbe);
        ArgumentNullException.ThrowIfNull(registry);

        _modelsRootDirectory = modelsRootDirectory;
        _safStreamSource = safStreamSource;
        _diskSpaceProbe = diskSpaceProbe;
        _registry = registry;
    }

    public Task<InstalledModelRecord> ImportFromSafAsync(
        ModelDescriptor descriptor,
        string contentUri,
        IReadOnlyDictionary<string, string>? companionContentUris = null,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentUri);

        foreach (var companion in descriptor.CompanionFiles)
        {
            if (companionContentUris is null
                || !companionContentUris.TryGetValue(companion.FileName, out var companionUri)
                || string.IsNullOrWhiteSpace(companionUri))
            {
                throw new ArgumentException(
                    $"Missing SAF content URI for required companion file '{companion.FileName}'.",
                    nameof(companionContentUris));
            }
        }

        return ModelStagingHelper.StageAndRegisterModelAsync(
            _modelsRootDirectory,
            _diskSpaceProbe,
            _registry,
            descriptor,
            openPrimaryStreamAsync: token => _safStreamSource.OpenReadAsync(contentUri, token),
            openCompanionStreamAsync: (companion, token) => _safStreamSource.OpenReadAsync(companionContentUris![companion.FileName], token),
            importedViaSaf: true,
            progress,
            ct);
    }
}
