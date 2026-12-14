using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Services;

public sealed class ModelDownloadManager
{
    private readonly string _modelsRootDirectory;
    private readonly HttpClient _httpClient;
    private readonly IDiskSpaceProbe _diskSpaceProbe;
    private readonly InstalledModelRegistry _registry;

    public ModelDownloadManager(
        string modelsRootDirectory,
        HttpClient httpClient,
        IDiskSpaceProbe diskSpaceProbe,
        InstalledModelRegistry registry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelsRootDirectory);
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(diskSpaceProbe);
        ArgumentNullException.ThrowIfNull(registry);

        _modelsRootDirectory = modelsRootDirectory;
        _httpClient = httpClient;
        _diskSpaceProbe = diskSpaceProbe;
        _registry = registry;
    }

    public Task<InstalledModelRecord> DownloadModelAsync(
        ModelDescriptor descriptor,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        return ModelStagingHelper.StageAndRegisterModelAsync(
            _modelsRootDirectory,
            _diskSpaceProbe,
            _registry,
            descriptor,
            openPrimaryStreamAsync: token => OpenHttpStreamAsync(descriptor.DownloadUrl, token),
            openCompanionStreamAsync: (companion, token) => OpenHttpStreamAsync(companion.DownloadUrl, token),
            importedViaSaf: false,
            progress,
            ct);
    }

    public async Task<bool> DeleteModelVersionAsync(
        string modelId,
        string version,
        Func<string, bool>? isModelActiveGuard = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        if (isModelActiveGuard?.Invoke(modelId) == true)
        {
            throw new InvalidOperationException($"Cannot delete model '{modelId}' (version '{version}') while it is active.");
        }

        var record = await _registry.FindAsync(modelId, version, ct).ConfigureAwait(false);
        if (record is null)
        {
            return false;
        }

        var versionDir = Path.GetDirectoryName(record.PrimaryFilePath);
        if (!string.IsNullOrWhiteSpace(versionDir) && Directory.Exists(versionDir))
        {
            Directory.Delete(versionDir, recursive: true);
        }

        return await _registry.RemoveAsync(modelId, version, ct).ConfigureAwait(false);
    }

    public async Task<long> CleanupObsoleteVersionsAsync(
        string modelId,
        string keepVersion,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keepVersion);

        long reclaimedBytes = 0;

        var obsoleteRecords = await _registry.RemoveWhereAsync(
            r => string.Equals(r.ModelId, modelId, StringComparison.OrdinalIgnoreCase)
                 && !string.Equals(r.Version, keepVersion, StringComparison.OrdinalIgnoreCase),
            ct).ConfigureAwait(false);

        foreach (var record in obsoleteRecords)
        {
            var versionDir = Path.GetDirectoryName(record.PrimaryFilePath);
            if (!string.IsNullOrWhiteSpace(versionDir) && Directory.Exists(versionDir))
            {
                reclaimedBytes += CalculateDirectorySize(versionDir);
                Directory.Delete(versionDir, recursive: true);
            }
        }

        if (Directory.Exists(_modelsRootDirectory))
        {
            foreach (var category in Enum.GetNames<ModelCategory>())
            {
                var modelDir = Path.Combine(_modelsRootDirectory, category.ToLowerInvariant(), modelId);
                if (!Directory.Exists(modelDir))
                {
                    continue;
                }

                foreach (var tmpFile in Directory.GetFiles(modelDir, "*.tmp", SearchOption.AllDirectories))
                {
                    try
                    {
                        var length = new FileInfo(tmpFile).Length;
                        File.Delete(tmpFile);
                        reclaimedBytes += length;
                    }
                    catch (IOException)
                    {
                        // Skip files currently locked by an in-progress transfer.
                    }
                }
            }
        }

        return reclaimedBytes;
    }

    private async Task<Stream> OpenHttpStreamAsync(string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        try
        {
            response.EnsureSuccessStatusCode();
            var contentStream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            return new ResponseDisposingStream(contentStream, response);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private static long CalculateDirectorySize(string directoryPath)
    {
        long total = 0;
        foreach (var file in Directory.EnumerateFiles(directoryPath, "*", SearchOption.AllDirectories))
        {
            total += new FileInfo(file).Length;
        }

        return total;
    }

    private sealed class ResponseDisposingStream(Stream inner, HttpResponseMessage response) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => inner.ReadAsync(buffer, cancellationToken);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                response.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync().ConfigureAwait(false);
            response.Dispose();
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
}
