using System.Collections.Concurrent;
using Avalonia.Media.Imaging;

namespace Miharu.Desktop.Services;

/// <summary>
/// Loads cached WebP cover thumbnails off the UI thread with a bounded in-memory LRU cache
/// and deduplicated concurrent loads.
/// </summary>
/// <remarks>
/// Evicted <see cref="Bitmap"/> instances are intentionally NOT disposed immediately upon LRU eviction
/// because an active Avalonia <c>Image</c> control in the visual tree may still reference them;
/// evicted entries are released for GC and remaining cached bitmaps are disposed on shutdown.
/// </remarks>
public sealed class AsyncCoverImageLoader : IDisposable
{
    private readonly int _maxEntries;
    private readonly Lock _cacheLock = new();
    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<CacheEntry> _lruOrder = new();
    private readonly ConcurrentDictionary<string, Task<Bitmap?>> _inFlight = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public AsyncCoverImageLoader(int maxEntries = 160)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEntries);
        _maxEntries = maxEntries;
    }

    /// <summary>
    /// Asynchronously loads a decoded <see cref="Bitmap"/> for <paramref name="coverPath"/> off the UI thread.
    /// Returns <see langword="null"/> if the path is missing, unreadable, corrupt, or cancelled.
    /// </summary>
    public async Task<Bitmap?> LoadAsync(string? coverPath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(coverPath) || _disposed || cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        string normalizedPath;
        try
        {
            normalizedPath = Path.GetFullPath(coverPath);
        }
        catch (Exception)
        {
            return null;
        }

        if (TryGetCached(normalizedPath, out Bitmap? cached))
        {
            return cached;
        }

        Task<Bitmap?> loadTask = _inFlight.GetOrAdd(
            normalizedPath,
            path => Task.Run(() => DecodeAndCache(path), CancellationToken.None));

        try
        {
            Bitmap? bitmap = await loadTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            return _disposed || cancellationToken.IsCancellationRequested ? null : bitmap;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            if (loadTask.IsCompleted)
            {
                _inFlight.TryRemove(new KeyValuePair<string, Task<Bitmap?>>(normalizedPath, loadTask));
            }
        }
    }

    /// <summary>
    /// Drops all retained in-memory cover bitmap entries so subsequent loads re-read from disk.
    /// Does not immediately dispose bitmaps because active <c>Image</c> controls may still reference them.
    /// </summary>
    public void ClearMemoryCache()
    {
        lock (_cacheLock)
        {
            if (_disposed)
            {
                return;
            }

            _entries.Clear();
            _lruOrder.Clear();
        }
    }

    /// <summary>
    /// Clears the cache and disposes remaining retained bitmaps. Call only during application shutdown
    /// after views are detached from the visual tree.
    /// </summary>
    public void Dispose()
    {
        List<Bitmap> toDispose;
        lock (_cacheLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            toDispose = new List<Bitmap>(_entries.Count);
            foreach (CacheEntry entry in _lruOrder)
            {
                toDispose.Add(entry.Bitmap);
            }

            _entries.Clear();
            _lruOrder.Clear();
        }

        foreach (Bitmap bitmap in toDispose)
        {
            try
            {
                bitmap.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // Ignore if already disposed.
            }
        }
    }

    private bool TryGetCached(string normalizedPath, out Bitmap? bitmap)
    {
        lock (_cacheLock)
        {
            if (!_disposed && _entries.TryGetValue(normalizedPath, out LinkedListNode<CacheEntry>? node))
            {
                DateTime? currentWriteUtc = TryGetLastWriteTimeUtc(normalizedPath);
                if (currentWriteUtc is not null && currentWriteUtc.Value == node.Value.LastWriteTimeUtc)
                {
                    _lruOrder.Remove(node);
                    _lruOrder.AddFirst(node);
                    bitmap = node.Value.Bitmap;
                    return true;
                }

                // File changed or disappeared; drop stale reference without disposing while UI may still render it.
                _lruOrder.Remove(node);
                _entries.Remove(normalizedPath);
            }
        }

        bitmap = null;
        return false;
    }

    private Bitmap? DecodeAndCache(string normalizedPath)
    {
        if (_disposed || !File.Exists(normalizedPath))
        {
            return null;
        }

        DateTime? lastWriteUtc = TryGetLastWriteTimeUtc(normalizedPath);
        if (lastWriteUtc is null)
        {
            return null;
        }

        Bitmap? decoded;
        try
        {
            using var stream = new FileStream(
                normalizedPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                useAsync: false);

            if (stream.Length == 0)
            {
                return null;
            }

            decoded = new Bitmap(stream);
        }
        catch (Exception)
        {
            return null;
        }

        lock (_cacheLock)
        {
            if (_disposed)
            {
                decoded.Dispose();
                return null;
            }

            if (_entries.TryGetValue(normalizedPath, out LinkedListNode<CacheEntry>? existing))
            {
                _lruOrder.Remove(existing);
                _entries.Remove(normalizedPath);
            }

            var entry = new CacheEntry(normalizedPath, decoded, lastWriteUtc.Value);
            var node = new LinkedListNode<CacheEntry>(entry);
            _lruOrder.AddFirst(node);
            _entries[normalizedPath] = node;

            while (_entries.Count > _maxEntries && _lruOrder.Last is { } oldest)
            {
                // Do not Dispose() evicted bitmaps immediately; active Image controls may still bind to them.
                _lruOrder.RemoveLast();
                _entries.Remove(oldest.Value.Path);
            }
        }

        return decoded;
    }

    private static DateTime? TryGetLastWriteTimeUtc(string path)
    {
        try
        {
            return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private sealed record CacheEntry(string Path, Bitmap Bitmap, DateTime LastWriteTimeUtc);
}
