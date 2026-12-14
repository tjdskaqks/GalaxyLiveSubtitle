using Android.Content;
using Android.OS;
using Android.OS.Storage;
using Android.Util;
using GalaxyLiveSubtitle.Core.Abstractions;

namespace GalaxyLiveSubtitle.Android.Platform;

/// <summary>
/// Android-native disk space probe using <see cref="StatFs"/> and API 26+ <see cref="StorageManager"/>.
/// Avoids the <c>DriveInfo(Path.GetPathRoot("/data/user/0/..."))</c> bug where <c>"/"</c> probes
/// Android's read-only rootfs (0 bytes free) instead of the writable <c>/data</c> partition.
/// </summary>
public sealed class AndroidDiskSpaceProbe : IDiskSpaceProbe
{
    private const string LogTag = "GalaxyLiveSubtitle.Storage";
    private readonly Context _context;

    public AndroidDiskSpaceProbe(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context.ApplicationContext ?? context;
    }

    public long GetAvailableFreeSpaceBytes(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        var existingPath = FileSystemDiskSpaceProbe.ResolveDriveProbeTarget(
            directoryPath,
            isWindows: false,
            Directory.Exists);

        long statFsBytes = 0;
        try
        {
            using var statFs = new StatFs(existingPath);
            statFsBytes = Math.Max(0L, statFs.AvailableBytes);
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"StatFs probe failed for '{existingPath}': {ex.Message}");
        }

        long allocatableBytes = 0;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            try
            {
                if (_context.GetSystemService(Context.StorageService) is StorageManager storageManager)
                {
                    using var javaDir = new Java.IO.File(existingPath);
                    var uuid = storageManager.GetUuidForPath(javaDir);
                    allocatableBytes = Math.Max(0L, storageManager.GetAllocatableBytes(uuid));
                }
            }
            catch (Exception ex)
            {
                // Knox Secure Folder or custom storage volumes may reject StorageManager UUID lookup.
                Log.Debug(LogTag, $"StorageManager allocatable probe skipped for '{existingPath}': {ex.Message}");
            }
        }

        var best = Math.Max(statFsBytes, allocatableBytes);
        if (best > 0)
        {
            return best;
        }

        try
        {
            using var javaFile = new Java.IO.File(existingPath);
            var usable = javaFile.UsableSpace;
            if (usable > 0)
            {
                return usable;
            }
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"Java.IO.File.UsableSpace fallback failed for '{existingPath}': {ex.Message}");
        }

        return best;
    }
}
