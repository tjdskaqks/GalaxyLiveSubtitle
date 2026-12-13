using System.Text.Json;
using System.Text.Json.Serialization;
using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Services;

public sealed class InstalledModelRegistry
{
    public const string RegistryFileName = "installed_models.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private readonly string _modelsRootDirectory;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    public InstalledModelRegistry(string modelsRootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelsRootDirectory);
        _modelsRootDirectory = modelsRootDirectory;
    }

    public string RegistryFilePath => Path.Combine(_modelsRootDirectory, RegistryFileName);

    public async Task<IReadOnlyList<InstalledModelRecord>> GetAllAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ReadUnsafeAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<InstalledModelRecord?> FindAsync(string modelId, string? version = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        var records = await GetAllAsync(ct).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(version))
        {
            return records.FirstOrDefault(r =>
                string.Equals(r.ModelId, modelId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(r.Version, version, StringComparison.OrdinalIgnoreCase));
        }

        return records
            .Where(r => string.Equals(r.ModelId, modelId, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(r => r.InstalledAtUtc)
            .FirstOrDefault();
    }

    public async Task UpsertAsync(InstalledModelRecord record, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var records = await ReadUnsafeAsync(ct).ConfigureAwait(false);
            records.RemoveAll(r =>
                string.Equals(r.ModelId, record.ModelId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(r.Version, record.Version, StringComparison.OrdinalIgnoreCase));
            records.Add(record);

            await WriteAtomicUnsafeAsync(records, ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<bool> RemoveAsync(string modelId, string version, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var records = await ReadUnsafeAsync(ct).ConfigureAwait(false);
            var removed = records.RemoveAll(r =>
                string.Equals(r.ModelId, modelId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(r.Version, version, StringComparison.OrdinalIgnoreCase));

            if (removed == 0)
            {
                return false;
            }

            await WriteAtomicUnsafeAsync(records, ct).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<IReadOnlyList<InstalledModelRecord>> RemoveWhereAsync(
        Func<InstalledModelRecord, bool> predicate,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var records = await ReadUnsafeAsync(ct).ConfigureAwait(false);
            var toRemove = records.Where(predicate).ToList();
            if (toRemove.Count == 0)
            {
                return [];
            }

            records.RemoveAll(r => toRemove.Contains(r));
            await WriteAtomicUnsafeAsync(records, ct).ConfigureAwait(false);
            return toRemove;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task<List<InstalledModelRecord>> ReadUnsafeAsync(CancellationToken ct)
    {
        if (!File.Exists(RegistryFilePath))
        {
            return [];
        }

        var json = await File.ReadAllTextAsync(RegistryFilePath, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<InstalledModelRecord>>(json, SerializerOptions) ?? [];
    }

    private async Task WriteAtomicUnsafeAsync(List<InstalledModelRecord> records, CancellationToken ct)
    {
        Directory.CreateDirectory(_modelsRootDirectory);
        var tmpPath = Path.Combine(_modelsRootDirectory, $"{RegistryFileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            var json = JsonSerializer.Serialize(records, SerializerOptions);
            await File.WriteAllTextAsync(tmpPath, json, ct).ConfigureAwait(false);
            File.Move(tmpPath, RegistryFilePath, overwrite: true);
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
    }
}
