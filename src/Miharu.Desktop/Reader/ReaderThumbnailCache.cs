using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace Miharu.Desktop.Reader;

/// <summary>
/// Thread-safe, bounded LRU cache storing low-resolution Reader page thumbnails as
/// <see cref="PixelFormats.Bgra8888"/> premultiplied Avalonia <see cref="WriteableBitmap"/> instances.
/// Strictly separate from <c>PageCacheCoordinator</c> so thumbnails never evict full-resolution pages.
/// Visible entries are reference-pinned so evicted bitmaps are never disposed while bound to the UI.
/// </summary>
public sealed class ReaderThumbnailCache : IDisposable
{
    public const int DefaultMaxEntries = 160;
    public const long DefaultMaxMemoryBytes = 24L * 1024 * 1024;

    private readonly int _maxEntries;
    private readonly long _maxMemoryBytes;
    private readonly Action<IDisposable> _disposeBitmap;
    private readonly Lock _gate = new();

    private readonly Dictionary<ThumbnailCacheKey, LinkedListNode<CacheEntry>> _map = [];
    private readonly LinkedList<CacheEntry> _lru = [];
    private long _currentMemoryBytes;
    private bool _disposed;

    public ReaderThumbnailCache(
        int maxEntries = DefaultMaxEntries,
        long maxMemoryBytes = DefaultMaxMemoryBytes,
        Action<IDisposable>? disposeBitmap = null)
    {
        _maxEntries = Math.Max(1, maxEntries);
        _maxMemoryBytes = Math.Max(1024, maxMemoryBytes);
        _disposeBitmap = disposeBitmap ?? (static d => d.Dispose());
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _map.Count;
            }
        }
    }

    public long CurrentMemoryBytes
    {
        get
        {
            lock (_gate)
            {
                return _currentMemoryBytes;
            }
        }
    }

    /// <summary>
    /// Converts a SkiaSharp <see cref="SKBitmap"/> into a <see cref="PixelFormats.Bgra8888"/> premultiplied
    /// <see cref="WriteableBitmap"/> matching Windows SkiaSharp native channel order (zero Red/Blue swap).
    /// </summary>
    public static (WriteableBitmap Bitmap, long SizeBytes) CreateWriteableBitmapFromSkia(SKBitmap source)
    {
        ArgumentNullException.ThrowIfNull(source);

        int width = Math.Max(1, source.Width);
        int height = Math.Max(1, source.Height);
        var targetInfo = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);

        SKBitmap? converted = null;
        SKBitmap bgra = source;
        if (source.ColorType != SKColorType.Bgra8888 || source.AlphaType != SKAlphaType.Premul)
        {
            converted = new SKBitmap(targetInfo);
            using (var canvas = new SKCanvas(converted))
            {
                canvas.Clear(SKColors.Transparent);
                canvas.DrawBitmap(source, 0, 0);
                canvas.Flush();
            }

            bgra = converted;
        }

        try
        {
            var wb = new WriteableBitmap(
                new PixelSize(width, height),
                new Vector(96, 96),
                PixelFormats.Bgra8888,
                AlphaFormat.Premul);

            using (ILockedFramebuffer fb = wb.Lock())
            {
                int srcRowBytes = bgra.RowBytes;
                int dstRowBytes = fb.RowBytes;
                int copyRowBytes = Math.Min(srcRowBytes, dstRowBytes);
                nint srcPtr = bgra.GetPixels();
                nint dstPtr = fb.Address;

                byte[] rowBuffer = new byte[copyRowBytes];
                for (int y = 0; y < height; y++)
                {
                    Marshal.Copy(srcPtr + (y * srcRowBytes), rowBuffer, 0, copyRowBytes);
                    Marshal.Copy(rowBuffer, 0, dstPtr + (y * dstRowBytes), copyRowBytes);
                }
            }

            return (wb, (long)width * height * 4L);
        }
        finally
        {
            converted?.Dispose();
        }
    }

    /// <summary>
    /// Attempts to retrieve and pin an existing cached thumbnail bitmap.
    /// Call <see cref="Release"/> once the item detaches its reference.
    /// </summary>
    public bool TryAcquire(ThumbnailCacheKey key, out IDisposable? bitmap)
    {
        lock (_gate)
        {
            if (_disposed || !_map.TryGetValue(key, out LinkedListNode<CacheEntry>? node))
            {
                bitmap = null;
                return false;
            }

            node.Value.RefCount++;
            _lru.Remove(node);
            _lru.AddFirst(node);
            bitmap = node.Value.Bitmap;
            return true;
        }
    }

    /// <summary>
    /// Inserts or replaces a thumbnail bitmap (returning it already pinned with ref-count 1 when <paramref name="acquirePin"/> is true).
    /// </summary>
    public IDisposable Store(
        ThumbnailCacheKey key,
        IDisposable bitmap,
        long sizeBytes,
        bool acquirePin = true)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        long safeBytes = Math.Max(1, sizeBytes);
        List<IDisposable> toDispose = [];

        lock (_gate)
        {
            if (_disposed)
            {
                toDispose.Add(bitmap);
            }
            else if (_map.TryGetValue(key, out LinkedListNode<CacheEntry>? existing))
            {
                // Replace only if not pinned; otherwise keep the existing pinned instance and dispose duplicate.
                if (existing.Value.RefCount > 0)
                {
                    if (acquirePin)
                    {
                        existing.Value.RefCount++;
                    }

                    _lru.Remove(existing);
                    _lru.AddFirst(existing);
                    toDispose.Add(bitmap);
                    bitmap = existing.Value.Bitmap;
                }
                else
                {
                    _currentMemoryBytes -= existing.Value.SizeBytes;
                    toDispose.Add(existing.Value.Bitmap);
                    existing.Value.Bitmap = bitmap;
                    existing.Value.SizeBytes = safeBytes;
                    existing.Value.RefCount = acquirePin ? 1 : 0;
                    _currentMemoryBytes += safeBytes;
                    _lru.Remove(existing);
                    _lru.AddFirst(existing);
                }
            }
            else
            {
                var entry = new CacheEntry(key, bitmap, safeBytes, acquirePin ? 1 : 0);
                var node = new LinkedListNode<CacheEntry>(entry);
                _lru.AddFirst(node);
                _map[key] = node;
                _currentMemoryBytes += safeBytes;
            }

            EvictUnpinnedLocked(toDispose);
        }

        DisposeAll(toDispose);
        return bitmap;
    }

    /// <summary>
    /// Releases a previously acquired pin on <paramref name="key"/>. Disposes the bitmap if it was marked for eviction.
    /// Must be called only AFTER any UI binding referencing the bitmap has been cleared.
    /// </summary>
    public void Release(ThumbnailCacheKey key)
    {
        IDisposable? toDispose = null;

        lock (_gate)
        {
            if (_map.TryGetValue(key, out LinkedListNode<CacheEntry>? node))
            {
                if (node.Value.RefCount > 0)
                {
                    node.Value.RefCount--;
                }

                if (node.Value.RefCount == 0 && (node.Value.PendingRemoval || _disposed))
                {
                    _lru.Remove(node);
                    _map.Remove(key);
                    _currentMemoryBytes -= node.Value.SizeBytes;
                    toDispose = node.Value.Bitmap;
                }
                else if (node.Value.RefCount == 0)
                {
                    List<IDisposable> evicted = [];
                    EvictUnpinnedLocked(evicted);
                    if (evicted.Count > 0)
                    {
                        DisposeAll(evicted);
                    }
                }
            }
        }

        if (toDispose is not null)
        {
            _disposeBitmap(toDispose);
        }
    }

    /// <summary>
    /// Removes all entries belonging to <paramref name="chapterId"/> (deferring disposal of any pinned entries until released).
    /// </summary>
    public void ClearChapter(Guid chapterId)
    {
        List<IDisposable> toDispose = [];

        lock (_gate)
        {
            LinkedListNode<CacheEntry>? current = _lru.First;
            while (current is not null)
            {
                LinkedListNode<CacheEntry>? next = current.Next;
                if (current.Value.Key.ChapterId == chapterId)
                {
                    if (current.Value.RefCount == 0)
                    {
                        _lru.Remove(current);
                        _map.Remove(current.Value.Key);
                        _currentMemoryBytes -= current.Value.SizeBytes;
                        toDispose.Add(current.Value.Bitmap);
                    }
                    else
                    {
                        current.Value.PendingRemoval = true;
                    }
                }

                current = next;
            }
        }

        DisposeAll(toDispose);
    }

    public void Dispose()
    {
        List<IDisposable> toDispose = [];

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            LinkedListNode<CacheEntry>? current = _lru.First;
            while (current is not null)
            {
                LinkedListNode<CacheEntry>? next = current.Next;
                if (current.Value.RefCount == 0)
                {
                    toDispose.Add(current.Value.Bitmap);
                    _lru.Remove(current);
                    _map.Remove(current.Value.Key);
                    _currentMemoryBytes -= current.Value.SizeBytes;
                }
                else
                {
                    current.Value.PendingRemoval = true;
                }

                current = next;
            }
        }

        DisposeAll(toDispose);
    }

    private void EvictUnpinnedLocked(List<IDisposable> toDispose)
    {
        LinkedListNode<CacheEntry>? node = _lru.Last;
        while (node is not null && (_map.Count > _maxEntries || _currentMemoryBytes > _maxMemoryBytes))
        {
            LinkedListNode<CacheEntry>? previous = node.Previous;
            if (node.Value.RefCount == 0)
            {
                _lru.Remove(node);
                _map.Remove(node.Value.Key);
                _currentMemoryBytes -= node.Value.SizeBytes;
                toDispose.Add(node.Value.Bitmap);
            }

            node = previous;
        }
    }

    private void DisposeAll(List<IDisposable> items)
    {
        foreach (IDisposable item in items)
        {
            try
            {
                _disposeBitmap(item);
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }

    private sealed class CacheEntry(ThumbnailCacheKey key, IDisposable bitmap, long sizeBytes, int refCount)
    {
        public ThumbnailCacheKey Key { get; } = key;
        public IDisposable Bitmap { get; set; } = bitmap;
        public long SizeBytes { get; set; } = sizeBytes;
        public int RefCount { get; set; } = refCount;
        public bool PendingRemoval { get; set; }
    }
}

/// <summary>
/// Lookup key for <see cref="ReaderThumbnailCache"/>.
/// </summary>
public readonly record struct ThumbnailCacheKey(Guid ChapterId, int PageIndex);
