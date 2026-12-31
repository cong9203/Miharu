using Miharu.Desktop.Reader;
using Xunit;

namespace Miharu.Desktop.Tests;

public sealed class ReaderThumbnailCacheTests
{
    [Fact]
    public void Store_EvictsLeastRecentlyUsedUnpinnedEntriesByCount()
    {
        var chapterId = Guid.NewGuid();
        var disposed = new List<string>();
        using var cache = new ReaderThumbnailCache(maxEntries: 2, maxMemoryBytes: 1024 * 1024);

        var e0 = new TrackingDisposable("0", disposed);
        var e1 = new TrackingDisposable("1", disposed);
        var e2 = new TrackingDisposable("2", disposed);

        cache.Store(new ThumbnailCacheKey(chapterId, 0), e0, 100, acquirePin: false);
        cache.Store(new ThumbnailCacheKey(chapterId, 1), e1, 100, acquirePin: false);
        // Touch entry 0 so entry 1 becomes LRU.
        Assert.True(cache.TryAcquire(new ThumbnailCacheKey(chapterId, 0), out _));
        cache.Release(new ThumbnailCacheKey(chapterId, 0));

        cache.Store(new ThumbnailCacheKey(chapterId, 2), e2, 100, acquirePin: false);

        Assert.Equal(2, cache.Count);
        Assert.Equal(["1"], disposed);
    }

    [Fact]
    public void Store_SkipsPinnedEntriesDuringEvictionAndDisposesOnReleaseAfterClear()
    {
        var chapterId = Guid.NewGuid();
        var disposed = new List<string>();
        using var cache = new ReaderThumbnailCache(maxEntries: 1, maxMemoryBytes: 1024);

        var pinned = new TrackingDisposable("pinned", disposed);
        var unpinned = new TrackingDisposable("unpinned", disposed);

        cache.Store(new ThumbnailCacheKey(chapterId, 0), pinned, 600, acquirePin: true);
        cache.Store(new ThumbnailCacheKey(chapterId, 1), unpinned, 600, acquirePin: false);

        // Entry 1 should be evicted instead of pinned entry 0.
        Assert.Equal(["unpinned"], disposed);

        cache.ClearChapter(chapterId);
        // Still pinned -> must NOT dispose yet.
        Assert.DoesNotContain("pinned", disposed);

        cache.Release(new ThumbnailCacheKey(chapterId, 0));
        Assert.Contains("pinned", disposed);
        Assert.Equal(0, cache.Count);
        Assert.Equal(0, cache.CurrentMemoryBytes);
    }

    [Fact]
    public void Dispose_IsIdempotentAndDisposesAllUnpinnedEntries()
    {
        var chapterId = Guid.NewGuid();
        var disposed = new List<string>();
        var cache = new ReaderThumbnailCache(maxEntries: 8, maxMemoryBytes: 8192);

        cache.Store(new ThumbnailCacheKey(chapterId, 0), new TrackingDisposable("a", disposed), 100, acquirePin: false);
        cache.Store(new ThumbnailCacheKey(chapterId, 1), new TrackingDisposable("b", disposed), 100, acquirePin: false);

        cache.Dispose();
        cache.Dispose();

        Assert.Equal(2, disposed.Count);
        Assert.Equal(0, cache.Count);
    }

    private sealed class TrackingDisposable(string name, List<string> disposed) : IDisposable
    {
        private bool _isDisposed;

        public void Dispose()
        {
            if (!_isDisposed)
            {
                _isDisposed = true;
                disposed.Add(name);
            }
        }
    }
}
