namespace Miharu.ReadingEngine.Caching;

internal sealed class CacheEntry<TPage>
    where TPage : IDisposable
{
    private int _refCount = 1; // Initial reference owned by the cache slot.
    private int _disposed;

    public CacheEntry(PageCacheKey key, TPage page, long estimatedSizeBytes)
    {
        Key = key;
        Page = page;
        EstimatedSizeBytes = estimatedSizeBytes;
    }

    public PageCacheKey Key { get; }

    public TPage Page { get; }

    public long EstimatedSizeBytes { get; }

    public LinkedListNode<CacheEntry<TPage>>? Node { get; set; }

    public PageLease<TPage>? TryCreateLease()
    {
        while (true)
        {
            var current = Volatile.Read(ref _refCount);
            if (current <= 0)
            {
                return null;
            }

            if (Interlocked.CompareExchange(ref _refCount, current + 1, current) == current)
            {
                return new PageLease<TPage>(this);
            }
        }
    }

    public void Release()
    {
        var remaining = Interlocked.Decrement(ref _refCount);
        if (remaining == 0 && Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            Page.Dispose();
        }
    }
}

/// <summary>
/// Reference-counted ownership lease for a cached page. The underlying <typeparamref name="TPage"/>
/// is disposed only after it has been evicted from the cache and every active lease is disposed.
/// </summary>
public sealed class PageLease<TPage> : IDisposable
    where TPage : IDisposable
{
    private CacheEntry<TPage>? _entry;

    internal PageLease(CacheEntry<TPage> entry)
    {
        _entry = entry;
        Key = entry.Key;
        EstimatedSizeBytes = entry.EstimatedSizeBytes;
    }

    /// <summary>
    /// Gets the cache key identifying the leased page.
    /// </summary>
    public PageCacheKey Key { get; }

    /// <summary>
    /// Gets the estimated memory size in bytes recorded for the leased page.
    /// </summary>
    public long EstimatedSizeBytes { get; }

    /// <summary>
    /// Gets a value indicating whether this lease has been disposed.
    /// </summary>
    public bool IsDisposed => Volatile.Read(ref _entry) is null;

    /// <summary>
    /// Gets the underlying page resource. Throws <see cref="ObjectDisposedException"/> if this lease has been disposed.
    /// </summary>
    public TPage Page
    {
        get
        {
            var entry = Volatile.Read(ref _entry);
            ObjectDisposedException.ThrowIf(entry is null, this);
            return entry.Page;
        }
    }

    /// <summary>
    /// Creates an additional independent lease pointing to the same ref-counted entry.
    /// </summary>
    internal PageLease<TPage> AcquireDuplicate()
    {
        var entry = Volatile.Read(ref _entry);
        ObjectDisposedException.ThrowIf(entry is null, this);

        return entry.TryCreateLease()
            ?? throw new InvalidOperationException("Cannot duplicate a lease whose reference count has already reached zero.");
    }

    /// <summary>
    /// Releases this lease's reference to the cached page. Idempotent and thread-safe.
    /// </summary>
    public void Dispose()
    {
        var entry = Interlocked.Exchange(ref _entry, null);
        entry?.Release();
    }
}
