using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace GalaxyLiveSubtitle.Core.Services;

internal static class AtomicFileStore
{
    public static async Task WriteTextAtomicAsync(string targetPath, string content, CancellationToken ct = default)
    {
        var directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(tempPath, content, ct).ConfigureAwait(false);
            MoveFileAtomically(tempPath, targetPath);
        }
        finally
        {
            SafeDeleteFile(tempPath);
        }
    }

    public static Task WriteJsonAtomicAsync<T>(
        string targetPath,
        T value,
        JsonTypeInfo<T> jsonTypeInfo,
        CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(value, jsonTypeInfo);
        return WriteTextAtomicAsync(targetPath, json, ct);
    }

    public static void MoveFileAtomically(string sourceTempPath, string destinationPath)
        => File.Move(sourceTempPath, destinationPath, overwrite: true);

    public static void SafeDeleteFile(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Best-effort cleanup of temp file.
        }
    }
}
