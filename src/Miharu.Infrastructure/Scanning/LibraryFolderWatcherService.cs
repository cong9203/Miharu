using Miharu.Core.Abstractions;
using Miharu.Core.Models;

namespace Miharu.Infrastructure.Scanning;

/// <summary>
/// Off-thread, debounced <see cref="FileSystemWatcher"/> manager monitoring registered library roots.
/// Filters temporary/system files, supports scoped self-write suppression with post-release grace,
/// isolates per-root errors, and coalesces burst events into a single deduplicated scan trigger.
/// </summary>
public sealed class LibraryFolderWatcherService : ILibraryFolderWatcher
{
    public static readonly TimeSpan DefaultDebounceWindow = TimeSpan.FromMilliseconds(2000);
    public static readonly TimeSpan DefaultSuppressionGrace = TimeSpan.FromMilliseconds(2500);

    private const int WatcherInternalBufferSize = 64 * 1024;

    private static readonly string[] IgnoredSuffixes =
    [
        ".miharu.tmp",
        ".tmp",
        ".part",
        ".crdownload",
        ".download",
        ".partial"
    ];

    private static readonly HashSet<string> IgnoredExactFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Thumbs.db",
        "desktop.ini",
        ".DS_Store"
    };

    private readonly Lock _sync = new();
    private readonly TimeSpan _debounceWindow;
    private readonly Action<string, Exception>? _logError;
    private readonly Dictionary<Guid, WatchedRootEntry> _watchers = [];
    private readonly Dictionary<string, SuppressionEntry> _suppressions = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<Guid> _pendingRootIds = [];
    private IReadOnlyList<LibraryRoot> _configuredRoots = [];
    private Timer? _debounceTimer;
    private bool _isEnabled = true;
    private bool _disposed;

    public LibraryFolderWatcherService(
        TimeSpan? debounceWindow = null,
        Action<string, Exception>? logError = null)
    {
        _debounceWindow = debounceWindow is { TotalMilliseconds: > 0 } w ? w : DefaultDebounceWindow;
        _logError = logError;
    }

    /// <inheritdoc />
    public event EventHandler<LibraryFoldersChangedEventArgs>? FoldersChanged;

    /// <inheritdoc />
    public bool IsEnabled
    {
        get
        {
            lock (_sync)
            {
                return _isEnabled;
            }
        }
        set
        {
            lock (_sync)
            {
                if (_isEnabled == value || _disposed)
                {
                    return;
                }

                _isEnabled = value;
                if (!_isEnabled)
                {
                    DisposeAllWatchersLocked();
                    CancelDebounceTimerLocked();
                    _pendingRootIds.Clear();
                }
                else
                {
                    ReconcileWatchersLocked();
                }
            }
        }
    }

    /// <inheritdoc />
    public void UpdateRoots(IReadOnlyList<LibraryRoot> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _configuredRoots = roots.ToArray();
            if (_isEnabled)
            {
                ReconcileWatchersLocked();
            }
        }
    }

    /// <inheritdoc />
    public IDisposable SuppressPath(string directoryOrFilePath, TimeSpan? postReleaseGrace = null)
    {
        if (string.IsNullOrWhiteSpace(directoryOrFilePath))
        {
            return NoOpDisposable.Instance;
        }

        string normalized = NormalizePathForComparison(directoryOrFilePath);
        TimeSpan grace = postReleaseGrace ?? DefaultSuppressionGrace;

        lock (_sync)
        {
            if (_suppressions.TryGetValue(normalized, out SuppressionEntry? entry))
            {
                entry.ActiveCount++;
            }
            else
            {
                _suppressions[normalized] = new SuppressionEntry(activeCount: 1, graceUntilUtc: DateTimeOffset.MinValue);
            }
        }

        return new SuppressionScope(this, normalized, grace);
    }

    /// <summary>
    /// Determines whether a filesystem event path represents a library-relevant comic file,
    /// image, <c>ComicInfo.xml</c>, or directory (strictly ignoring temporary and system files).
    /// </summary>
    public static bool IsRelevantPath(string? fullPath, WatcherChangeTypes changeType)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            return false;
        }

        string fileName = Path.GetFileName(fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(fileName))
        {
            return false;
        }

        if (fileName.StartsWith('~') || IgnoredExactFileNames.Contains(fileName))
        {
            return false;
        }

        foreach (string suffix in IgnoredSuffixes)
        {
            if (fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (string.Equals(fileName, "ComicInfo.xml", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string ext = Path.GetExtension(fileName);
        if (!string.IsNullOrEmpty(ext))
        {
            return LaunchTargetClassifier.SupportedChapterFileExtensions.Contains(ext) ||
                   LaunchTargetClassifier.SupportedImageExtensions.Contains(ext);
        }

        // Extensionless paths may be directories (e.g., created/renamed/deleted chapter or series folders).
        if (changeType is WatcherChangeTypes.Deleted or WatcherChangeTypes.Renamed)
        {
            return true;
        }

        try
        {
            return Directory.Exists(fullPath);
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            DisposeAllWatchersLocked();
            CancelDebounceTimerLocked();
            _pendingRootIds.Clear();
            _suppressions.Clear();
        }
    }

    private void ReconcileWatchersLocked()
    {
        var desiredById = new Dictionary<Guid, string>();
        foreach (LibraryRoot root in _configuredRoots)
        {
            if (string.IsNullOrWhiteSpace(root.Path))
            {
                continue;
            }

            desiredById[root.Id] = NormalizePathForComparison(root.Path);
        }

        // Remove watchers for deleted or changed roots.
        var toRemove = new List<Guid>();
        foreach (KeyValuePair<Guid, WatchedRootEntry> kvp in _watchers)
        {
            if (!desiredById.TryGetValue(kvp.Key, out string? desiredPath) ||
                !string.Equals(kvp.Value.NormalizedPath, desiredPath, StringComparison.OrdinalIgnoreCase))
            {
                toRemove.Add(kvp.Key);
            }
        }

        foreach (Guid id in toRemove)
        {
            if (_watchers.Remove(id, out WatchedRootEntry? removed))
            {
                SafeDisposeWatcher(removed.Watcher);
            }
        }

        // Create watchers for newly added roots with strict per-root error isolation.
        foreach (KeyValuePair<Guid, string> kvp in desiredById)
        {
            if (_watchers.ContainsKey(kvp.Key))
            {
                continue;
            }

            TryCreateWatcherLocked(kvp.Key, kvp.Value);
        }
    }

    private void TryCreateWatcherLocked(Guid rootId, string normalizedPath)
    {
        try
        {
            if (!Directory.Exists(normalizedPath))
            {
                return;
            }

            var watcher = new FileSystemWatcher(normalizedPath)
            {
                IncludeSubdirectories = true,
                InternalBufferSize = WatcherInternalBufferSize,
                NotifyFilter = NotifyFilters.FileName |
                               NotifyFilters.DirectoryName |
                               NotifyFilters.LastWrite |
                               NotifyFilters.Size,
                EnableRaisingEvents = false
            };

            watcher.Created += (_, e) => OnFsEvent(rootId, e.FullPath, e.ChangeType);
            watcher.Changed += (_, e) => OnFsEvent(rootId, e.FullPath, e.ChangeType);
            watcher.Deleted += (_, e) => OnFsEvent(rootId, e.FullPath, e.ChangeType);
            watcher.Renamed += (_, e) =>
            {
                OnFsEvent(rootId, e.OldFullPath, WatcherChangeTypes.Renamed);
                OnFsEvent(rootId, e.FullPath, WatcherChangeTypes.Renamed);
            };
            watcher.Error += (_, e) => OnWatcherError(rootId, normalizedPath, e.GetException());

            watcher.EnableRaisingEvents = true;
            _watchers[rootId] = new WatchedRootEntry(rootId, normalizedPath, watcher);
        }
        catch (Exception ex)
        {
            // Never let a missing, disconnected, or permission-denied root disable other healthy roots.
            _logError?.Invoke($"LibraryFolderWatcherService failed to watch '{normalizedPath}'", ex);
        }
    }

    private void OnFsEvent(Guid rootId, string fullPath, WatcherChangeTypes changeType)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            return;
        }

        string normalized = NormalizePathForComparison(fullPath);

        lock (_sync)
        {
            if (_disposed || !_isEnabled)
            {
                return;
            }

            if (IsPathSuppressedLocked(normalized))
            {
                return;
            }
        }

        if (!IsRelevantPath(fullPath, changeType))
        {
            return;
        }

        ScheduleDebouncedRoot(rootId);
    }

    private void OnWatcherError(Guid rootId, string normalizedPath, Exception exception)
    {
        _logError?.Invoke($"LibraryFolderWatcherService error on '{normalizedPath}'", exception);

        lock (_sync)
        {
            if (_disposed || !_isEnabled)
            {
                return;
            }

            if (_watchers.Remove(rootId, out WatchedRootEntry? oldEntry))
            {
                SafeDisposeWatcher(oldEntry.Watcher);
            }

            // Re-create the watcher if the root is still reachable and queue a catch-up scan.
            TryCreateWatcherLocked(rootId, normalizedPath);
            if (Directory.Exists(normalizedPath))
            {
                ScheduleDebouncedRootLocked(rootId);
            }
        }
    }

    private void ScheduleDebouncedRoot(Guid rootId)
    {
        lock (_sync)
        {
            if (_disposed || !_isEnabled)
            {
                return;
            }

            ScheduleDebouncedRootLocked(rootId);
        }
    }

    private void ScheduleDebouncedRootLocked(Guid rootId)
    {
        _pendingRootIds.Add(rootId);
        if (_debounceTimer is null)
        {
            _debounceTimer = new Timer(OnDebounceTimerTick, null, _debounceWindow, Timeout.InfiniteTimeSpan);
        }
        else
        {
            _debounceTimer.Change(_debounceWindow, Timeout.InfiniteTimeSpan);
        }
    }

    private void OnDebounceTimerTick(object? state)
    {
        Guid[] rootIds;
        lock (_sync)
        {
            if (_disposed || !_isEnabled || _pendingRootIds.Count == 0)
            {
                return;
            }

            rootIds = _pendingRootIds.ToArray();
            _pendingRootIds.Clear();
            PruneExpiredSuppressionsLocked();
        }

        try
        {
            FoldersChanged?.Invoke(this, new LibraryFoldersChangedEventArgs(rootIds));
        }
        catch (Exception ex)
        {
            _logError?.Invoke("LibraryFolderWatcherService FoldersChanged handler failed", ex);
        }
    }

    private void ReleaseSuppression(string normalizedPath, TimeSpan grace)
    {
        lock (_sync)
        {
            if (!_suppressions.TryGetValue(normalizedPath, out SuppressionEntry? entry))
            {
                return;
            }

            entry.ActiveCount = Math.Max(0, entry.ActiveCount - 1);
            DateTimeOffset nextGrace = DateTimeOffset.UtcNow + grace;
            if (nextGrace > entry.GraceUntilUtc)
            {
                entry.GraceUntilUtc = nextGrace;
            }

            PruneExpiredSuppressionsLocked();
        }
    }

    private bool IsPathSuppressedLocked(string normalizedEventPath)
    {
        if (_suppressions.Count == 0)
        {
            return false;
        }

        PruneExpiredSuppressionsLocked();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        foreach (KeyValuePair<string, SuppressionEntry> kvp in _suppressions)
        {
            if (kvp.Value.ActiveCount <= 0 && kvp.Value.GraceUntilUtc <= now)
            {
                continue;
            }

            string suppressed = kvp.Key;
            if (string.Equals(normalizedEventPath, suppressed, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (normalizedEventPath.Length > suppressed.Length &&
                normalizedEventPath.StartsWith(suppressed, StringComparison.OrdinalIgnoreCase) &&
                normalizedEventPath[suppressed.Length] == Path.DirectorySeparatorChar)
            {
                return true;
            }
        }

        return false;
    }

    private void PruneExpiredSuppressionsLocked()
    {
        if (_suppressions.Count == 0)
        {
            return;
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        List<string>? expired = null;

        foreach (KeyValuePair<string, SuppressionEntry> kvp in _suppressions)
        {
            if (kvp.Value.ActiveCount <= 0 && kvp.Value.GraceUntilUtc <= now)
            {
                expired ??= [];
                expired.Add(kvp.Key);
            }
        }

        if (expired is not null)
        {
            foreach (string key in expired)
            {
                _suppressions.Remove(key);
            }
        }
    }

    private void DisposeAllWatchersLocked()
    {
        foreach (WatchedRootEntry entry in _watchers.Values)
        {
            SafeDisposeWatcher(entry.Watcher);
        }

        _watchers.Clear();
    }

    private void CancelDebounceTimerLocked()
    {
        _debounceTimer?.Dispose();
        _debounceTimer = null;
    }

    private static void SafeDisposeWatcher(FileSystemWatcher watcher)
    {
        try
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
        catch
        {
            // Ignore errors while tearing down disconnected watchers.
        }
    }

    private static string NormalizePathForComparison(string path)
    {
        try
        {
            string full = Path.GetFullPath(path.Trim());
            return full.Length > 3
                ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                : full;
        }
        catch
        {
            return path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }

    private sealed record WatchedRootEntry(Guid RootId, string NormalizedPath, FileSystemWatcher Watcher);

    private sealed class SuppressionEntry(int activeCount, DateTimeOffset graceUntilUtc)
    {
        public int ActiveCount { get; set; } = activeCount;
        public DateTimeOffset GraceUntilUtc { get; set; } = graceUntilUtc;
    }

    private sealed class SuppressionScope(LibraryFolderWatcherService owner, string normalizedPath, TimeSpan grace) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.ReleaseSuppression(normalizedPath, grace);
            }
        }
    }

    private sealed class NoOpDisposable : IDisposable
    {
        public static readonly NoOpDisposable Instance = new();
        public void Dispose() { }
    }
}
