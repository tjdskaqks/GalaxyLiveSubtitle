using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Ui;

/// <summary>
/// Thread-safe, token-guarded tracker for active model downloads/imports.
/// Prevents late out-of-order <see cref="IProgress{T}"/> callbacks posted from background threads
/// from resurrecting already-completed transfers and permanently disabling preset Hot-Swap buttons.
/// </summary>
public sealed class ActiveDownloadTracker
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, (long Token, DownloadProgress Progress)> _entries =
        new(StringComparer.OrdinalIgnoreCase);
    private long _nextToken;

    public bool HasActiveDownloads
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count > 0;
            }
        }
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    public long BeginTransfer(string modelId, DownloadProgress initialProgress)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentNullException.ThrowIfNull(initialProgress);

        lock (_lock)
        {
            var token = ++_nextToken;
            _entries[modelId] = (token, initialProgress);
            return token;
        }
    }

    public bool TryReportProgress(string modelId, long transferToken, DownloadProgress progress)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentNullException.ThrowIfNull(progress);

        lock (_lock)
        {
            if (!_entries.TryGetValue(modelId, out var existing) || existing.Token != transferToken)
            {
                return false;
            }

            _entries[modelId] = (transferToken, progress);
            return true;
        }
    }

    public void CompleteTransfer(string modelId, long transferToken)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            return;
        }

        lock (_lock)
        {
            if (_entries.TryGetValue(modelId, out var existing) && existing.Token == transferToken)
            {
                _entries.Remove(modelId);
            }
        }
    }

    public IReadOnlyDictionary<string, DownloadProgress> GetSnapshot()
    {
        lock (_lock)
        {
            if (_entries.Count == 0)
            {
                return new Dictionary<string, DownloadProgress>(StringComparer.OrdinalIgnoreCase);
            }

            var snapshot = new Dictionary<string, DownloadProgress>(_entries.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in _entries)
            {
                snapshot[key] = value.Progress;
            }

            return snapshot;
        }
    }
}
