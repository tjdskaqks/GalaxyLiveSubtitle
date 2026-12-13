using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Services;

public sealed class ModelCatalogService
{
    public const string CachedManifestFileName = "manifest.cached.json";

    private readonly string _cacheDirectory;
    private readonly HttpClient _httpClient;
    private readonly Func<string> _embeddedManifestProvider;

    public ModelCatalogService(
        string cacheDirectory,
        HttpClient httpClient,
        Func<string>? embeddedManifestProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        ArgumentNullException.ThrowIfNull(httpClient);

        _cacheDirectory = cacheDirectory;
        _httpClient = httpClient;
        _embeddedManifestProvider = embeddedManifestProvider ?? DefaultManifestResource.ReadJson;
    }

    public string CacheFilePath => Path.Combine(_cacheDirectory, CachedManifestFileName);

    public async Task<ModelsManifest> LoadCatalogAsync(CancellationToken ct = default)
    {
        if (File.Exists(CacheFilePath))
        {
            try
            {
                var cachedJson = await File.ReadAllTextAsync(CacheFilePath, ct).ConfigureAwait(false);
                return ModelManifestParser.Parse(cachedJson);
            }
            catch (Exception ex) when (ex is ManifestValidationException or IOException)
            {
                // Fall back to the embedded default manifest when local cache is corrupted or unreadable.
            }
        }

        var embeddedJson = _embeddedManifestProvider();
        return ModelManifestParser.Parse(embeddedJson);
    }

    public async Task<ModelsManifest> RefreshFromRemoteAsync(Uri? overrideUrl = null, CancellationToken ct = default)
    {
        var targetUri = overrideUrl;
        if (targetUri is null)
        {
            var current = await LoadCatalogAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(current.CatalogUrl)
                || !Uri.TryCreate(current.CatalogUrl, UriKind.Absolute, out targetUri))
            {
                throw new InvalidOperationException("No remote catalog URL was provided or configured in the manifest.");
            }
        }

        if (!targetUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new ManifestValidationException($"Remote catalog URL must use https://. Got '{targetUri}'.");
        }

        using var response = await _httpClient.GetAsync(targetUri, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var remoteJson = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var parsedManifest = ModelManifestParser.Parse(remoteJson);

        Directory.CreateDirectory(_cacheDirectory);
        var tmpPath = Path.Combine(_cacheDirectory, $"{CachedManifestFileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(tmpPath, remoteJson, ct).ConfigureAwait(false);
            File.Move(tmpPath, CacheFilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmpPath))
            {
                try
                {
                    File.Delete(tmpPath);
                }
                catch (IOException)
                {
                    // Best-effort cleanup of temp file.
                }
            }
        }

        return parsedManifest;
    }
}
