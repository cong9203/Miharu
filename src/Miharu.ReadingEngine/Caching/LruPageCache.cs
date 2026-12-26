using System.Diagnostics.CodeAnalysis;

namespace Miharu.ReadingEngine.Caching;

/// <summary>
/// Thread-safe, bounded LRU cache that enforces deterministic ref-counted disposal of evicted pages.
/// </summary>
public sealed class LruPageCache<TPage> : IDisposable
    where TPage : IDisposable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<PageCacheKey, CacheEntry<TPage>> _entries = new();
    private readonly LinkedList<CacheEntry<TPage>> _lruOrder = new();
    private readonly int _maxCachedPages;
    private readonly long? _maxMemoryBytes;

    private long _currentMemoryBytes;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of <see cref="LruPageCache{TPage}"/>.
    /// </summary>
    public LruPageCache(int maxCachedPages = 9, long? maxMemoryBytes = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCachedPages);

        if (maxMemoryBytes.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMemoryBytes.Value, nameof(maxMemoryBytes));
        }

        _maxCachedPages = maxCachedPages;
        _maxMemoryBytes = maxMemoryBytes;
    }

    /// <summary>
    /// Gets the maximum number of pages retained in the cache.
    /// </summary>
    public int MaxCachedPages => _maxCachedPages;

    /// <summary>
    /// Gets the optional memory budget in bytes, or <c>null</c> when disabled.
    /// </summary>
    public long? MaxMemoryBytes => _maxMemoryBytes;

    /// <summary>
    /// Gets the number of entries currently stored in the cache.
    /// </summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// Gets the total estimated memory usage in bytes of all entries currently stored in the cache.
    /// </summary>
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
    /// Attempts to acquire a ref-counted lease for the specified key and promotes it to most-recently-used.
    /// </summary>
    public bool TryAcquire(PageCacheKey key, [NotNullWhen(true)] out PageLease<TPage>? lease)
    {
        lock (_gate)
        {
            if (_disposed || !_entries.TryGetValue(key, out var entry))
            {
                lease = null;
                return false;
            }

            MoveToMostRecentlyUsed(entry);
            lease = entry.TryCreateLease();
            return lease is not null;
        }
    }

    /// <summary>
    /// Adds or replaces an entry in the cache without acquiring an external lease, evicting LRU tail entries as needed.
    /// </summary>
    public void AddOrUpdate(PageCacheKey key, TPage page, long estimatedSizeBytes = 0) =>
        _ = AddOrUpdateCore(key, page, estimatedSizeBytes, acquireLease: false);

    /// <summary>
    /// Adds or replaces an entry in the cache and returns a ref-counted lease to it, evicting LRU tail entries as needed.
    /// </summary>
    public PageLease<TPage> AddOrUpdateAndAcquire(PageCacheKey key, TPage page, long estimatedSizeBytes = 0) =>
        AddOrUpdateCore(key, page, estimatedSizeBytes, acquireLease: true)!;

    /// <summary>
    /// Checks whether the specified key is currently present in the cache without modifying recency.
    /// </summary>
    public bool Contains(PageCacheKey key)
    {
        lock (_gate)
        {
            return !_disposed && _entries.ContainsKey(key);
        }
    }

    /// <summary>
    /// Removes the specified entry from the cache if present. Its underlying resource is disposed once all active leases are released.
    /// </summary>
    public bool Remove(PageCacheKey key)
    {
        CacheEntry<TPage>? removed = null;

        lock (_gate)
        {
            if (_entries.Remove(key, out removed))
            {
                DetachEntry(removed);
            }
        }

        if (removed is null)
        {
            return false;
        }

        removed.Release();
        return true;
    }

    /// <summary>
    /// Evicts all entries from the cache. Underlying resources are disposed once all active leases are released.
    /// </summary>
    public void Clear()
    {
        List<CacheEntry<TPage>>? toRelease;

        lock (_gate)
        {
            toRelease = DrainAllUnsafe();
        }

        ReleaseEntries(toRelease);
    }

    /// <summary>
    /// Marks the cache as disposed and evicts all remaining entries.
    /// </summary>
    public void Dispose()
    {
        List<CacheEntry<TPage>>? toRelease;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            toRelease = DrainAllUnsafe();
        }

        ReleaseEntries(toRelease);
    }

    private PageLease<TPage>? AddOrUpdateCore(PageCacheKey key, TPage page, long estimatedSizeBytes, bool acquireLease)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentOutOfRangeException.ThrowIfNegative(estimatedSizeBytes);

        var newEntry = new CacheEntry<TPage>(key, page, estimatedSizeBytes);
        List<CacheEntry<TPage>>? toRelease = null;
        PageLease<TPage>? lease = null;
        var isDisposed = false;

        lock (_gate)
        {
            if (_disposed)
            {
                isDisposed = true;
            }
            else
            {
                if (_entries.Remove(key, out var existing))
                {
                    DetachEntry(existing);
                    toRelease ??= [];
                    toRelease.Add(existing);
                }

                var node = _lruOrder.AddFirst(newEntry);
                newEntry.Node = node;
                _entries[key] = newEntry;
                _currentMemoryBytes += estimatedSizeBytes;

                if (acquireLease)
                {
                    lease = newEntry.TryCreateLease();
                }

                while (_lruOrder.Count > 1 && ShouldEvictMore())
                {
                    var tailNode = _lruOrder.Last!;
                    var tailEntry = tailNode.Value;
                    _entries.Remove(tailEntry.Key);
                    DetachEntry(tailEntry);
                    toRelease ??= [];
                    toRelease.Add(tailEntry);
                }
            }
        }

        if (isDisposed)
        {
            page.Dispose();
            throw new ObjectDisposedException(nameof(LruPageCache<TPage>));
        }

        ReleaseEntries(toRelease);
        return lease;
    }

    private bool ShouldEvictMore() =>
        _entries.Count > _maxCachedPages ||
        (_maxMemoryBytes.HasValue && _currentMemoryBytes > _maxMemoryBytes.Value);

    private void MoveToMostRecentlyUsed(CacheEntry<TPage> entry)
    {
        var node = entry.Node;
        if (node is null || ReferenceEquals(_lruOrder.First, node))
        {
            return;
        }

        _lruOrder.Remove(node);
        _lruOrder.AddFirst(node);
    }

    private void DetachEntry(CacheEntry<TPage> entry)
    {
        var node = entry.Node;
        if (node is not null)
        {
            _lruOrder.Remove(node);
            entry.Node = null;
        }

        _currentMemoryBytes = Math.Max(0L, _currentMemoryBytes - entry.EstimatedSizeBytes);
    }

    private List<CacheEntry<TPage>>? DrainAllUnsafe()
    {
        if (_entries.Count == 0)
        {
            return null;
        }

        var list = new List<CacheEntry<TPage>>(_entries.Values);
        _entries.Clear();
        _lruOrder.Clear();
        foreach (var entry in list)
        {
            entry.Node = null;
        }

        _currentMemoryBytes = 0L;
        return list;
    }

    private static void ReleaseEntries(List<CacheEntry<TPage>>? entries)
    {
        if (entries is null)
        {
            return;
        }

        foreach (var entry in entries)
        {
            entry.Release();
        }
    }
}
