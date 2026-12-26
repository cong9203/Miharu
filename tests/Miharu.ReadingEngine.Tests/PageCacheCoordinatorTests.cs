using System.Collections.Concurrent;
using Miharu.ReadingEngine.Caching;

namespace Miharu.ReadingEngine.Tests;

public sealed class PageCacheCoordinatorTests
{
    [Fact]
    public void LruPageCache_ExceedingMaxPages_EvictsLeastRecentlyUsedAndDisposes()
    {
        var chapterId = Guid.NewGuid();
        var disposed = new List<int>();
        using var cache = new LruPageCache<TrackingPage>(maxCachedPages: 3);

        var p0 = new TrackingPage(0, () => disposed.Add(0));
        var p1 = new TrackingPage(1, () => disposed.Add(1));
        var p2 = new TrackingPage(2, () => disposed.Add(2));
        var p3 = new TrackingPage(3, () => disposed.Add(3));

        cache.AddOrUpdate(new PageCacheKey(chapterId, 0), p0, 100);
        cache.AddOrUpdate(new PageCacheKey(chapterId, 1), p1, 100);
        cache.AddOrUpdate(new PageCacheKey(chapterId, 2), p2, 100);

        // Touch page 0 so page 1 becomes LRU tail.
        Assert.True(cache.TryAcquire(new PageCacheKey(chapterId, 0), out var lease0));
        lease0.Dispose();

        cache.AddOrUpdate(new PageCacheKey(chapterId, 3), p3, 100);

        Assert.Equal(3, cache.Count);
        Assert.False(cache.Contains(new PageCacheKey(chapterId, 1)));
        Assert.True(cache.Contains(new PageCacheKey(chapterId, 0)));
        Assert.True(cache.Contains(new PageCacheKey(chapterId, 2)));
        Assert.True(cache.Contains(new PageCacheKey(chapterId, 3)));
        Assert.Equal([1], disposed);
        Assert.Equal(1, p1.DisposeCount);
        Assert.Equal(0, p0.DisposeCount);
    }

    [Fact]
    public void LruPageCache_ExceedingMemoryBudget_EvictsUntilWithinBudget()
    {
        var chapterId = Guid.NewGuid();
        using var cache = new LruPageCache<TrackingPage>(maxCachedPages: 10, maxMemoryBytes: 250);

        var p0 = new TrackingPage(0);
        var p1 = new TrackingPage(1);
        var p2 = new TrackingPage(2);
        var p3 = new TrackingPage(3);

        cache.AddOrUpdate(new PageCacheKey(chapterId, 0), p0, 100);
        cache.AddOrUpdate(new PageCacheKey(chapterId, 1), p1, 100);
        cache.AddOrUpdate(new PageCacheKey(chapterId, 2), p2, 150);

        // 100 + 100 + 150 = 350 > 250 -> evicts p0, leaving p1 (100) + p2 (150) = 250.
        Assert.Equal(2, cache.Count);
        Assert.Equal(250, cache.CurrentMemoryBytes);
        Assert.Equal(1, p0.DisposeCount);
        Assert.Equal(0, p1.DisposeCount);
        Assert.Equal(0, p2.DisposeCount);

        // Adding p3 (150) -> 400 > 250 -> evicts p1 (300 > 250) and p2 (150 <= 250).
        cache.AddOrUpdate(new PageCacheKey(chapterId, 3), p3, 150);

        Assert.Equal(1, cache.Count);
        Assert.Equal(150, cache.CurrentMemoryBytes);
        Assert.Equal(1, p1.DisposeCount);
        Assert.Equal(1, p2.DisposeCount);
        Assert.Equal(0, p3.DisposeCount);
    }

    [Fact]
    public void PageLease_EvictedWhileHeld_DisposesOnlyAfterAllLeasesReleased()
    {
        var chapterId = Guid.NewGuid();
        using var cache = new LruPageCache<TrackingPage>(maxCachedPages: 1);

        var p0 = new TrackingPage(0);
        var p1 = new TrackingPage(1);
        var key0 = new PageCacheKey(chapterId, 0);

        var leaseA = cache.AddOrUpdateAndAcquire(key0, p0, 100);
        Assert.True(cache.TryAcquire(key0, out var leaseB));

        // Evict page 0 while both leases are held.
        cache.AddOrUpdate(new PageCacheKey(chapterId, 1), p1, 100);
        Assert.Equal(0, p0.DisposeCount);
        Assert.Equal(0, leaseA.Page.Id);
        Assert.Equal(0, leaseB.Page.Id);

        // Release first lease: page 0 must still be alive.
        leaseA.Dispose();
        leaseA.Dispose(); // Idempotent double-dispose check.
        Assert.True(leaseA.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => leaseA.Page);
        Assert.Equal(0, p0.DisposeCount);

        // Release last lease: page 0 must now be disposed exactly once.
        leaseB.Dispose();
        Assert.Equal(1, p0.DisposeCount);
    }

    [Fact]
    public async Task GetPageAsync_ConcurrentRequestsForSameKey_DeduplicatesLoaderAndIssuesIndependentLeases()
    {
        var ct = TestContext.Current.CancellationToken;
        var chapterId = Guid.NewGuid();
        var key = new PageCacheKey(chapterId, 0);
        var loadCount = 0;
        var createdPage = new TrackingPage(0);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var coordinator = new PageCacheCoordinator<TrackingPage>(
            async (_, token) =>
            {
                Interlocked.Increment(ref loadCount);
                await gate.Task.WaitAsync(token);
                return new LoadedPage<TrackingPage>(createdPage, 128);
            },
            new PageCacheOptions { MaxCachedPages = 2, MaxConcurrentLoads = 2 });

        var tasks = Enumerable.Range(0, 5)
            .Select(_ => coordinator.GetPageAsync(key, ct))
            .ToArray();

        gate.SetResult();
        var leases = await Task.WhenAll(tasks);

        Assert.Equal(1, loadCount);
        Assert.Equal(5, leases.Length);

        // Evict from cache while all 5 leases are held.
        coordinator.Clear();
        Assert.Equal(0, createdPage.DisposeCount);

        foreach (var lease in leases)
        {
            Assert.Same(createdPage, lease.Page);
        }

        for (var i = 0; i < leases.Length - 1; i++)
        {
            leases[i].Dispose();
            Assert.Equal(0, createdPage.DisposeCount);
        }

        leases[^1].Dispose();
        Assert.Equal(1, createdPage.DisposeCount);
    }

    [Fact]
    public async Task UpdatePreloadWindow_RapidScrubbing_CancelsStalePreloadsAndDisposesDiscardedPages()
    {
        var ct = TestContext.Current.CancellationToken;
        var chapterId = Guid.NewGuid();
        var started = new ConcurrentDictionary<int, TaskCompletionSource>();
        var cancelled = new ConcurrentDictionary<int, bool>();
        var allPages = new ConcurrentBag<TrackingPage>();

        await using var coordinator = new PageCacheCoordinator<TrackingPage>(
            async (key, token) =>
            {
                var tcs = started.GetOrAdd(key.PageIndex, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
                tcs.TrySetResult();

                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
                catch (OperationCanceledException)
                {
                    cancelled[key.PageIndex] = true;
                    throw;
                }

                var page = new TrackingPage(key.PageIndex);
                allPages.Add(page);
                return new LoadedPage<TrackingPage>(page, 64);
            },
            new PageCacheOptions { MaxCachedPages = 7, PreloadRadius = 1, MaxConcurrentLoads = 4 });

        coordinator.UpdatePreloadWindow(chapterId, currentPageIndex: 1, totalPages: 20);

        await started.GetOrAdd(0, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task.WaitAsync(ct);
        await started.GetOrAdd(1, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task.WaitAsync(ct);
        await started.GetOrAdd(2, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task.WaitAsync(ct);

        // Scrub far forward; pages 0, 1, 2 must be cancelled.
        coordinator.UpdatePreloadWindow(chapterId, currentPageIndex: 12, totalPages: 20);

        await WaitUntilAsync(() => cancelled.ContainsKey(0) && cancelled.ContainsKey(1) && cancelled.ContainsKey(2), ct);

        Assert.True(cancelled.ContainsKey(0));
        Assert.True(cancelled.ContainsKey(1));
        Assert.True(cancelled.ContainsKey(2));
        Assert.Empty(allPages);
    }

    [Fact]
    public async Task DisposeAsync_CancelsInFlightAndDisposesAllUnleasedCachedPages()
    {
        var ct = TestContext.Current.CancellationToken;
        var chapterId = Guid.NewGuid();
        var cachedPage = new TrackingPage(0);
        var inFlightStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inFlightCancelled = false;

        var coordinator = new PageCacheCoordinator<TrackingPage>(
            async (key, token) =>
            {
                if (key.PageIndex == 0)
                {
                    return new LoadedPage<TrackingPage>(cachedPage, 100);
                }

                inFlightStarted.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
                catch (OperationCanceledException)
                {
                    inFlightCancelled = true;
                    throw;
                }

                return new LoadedPage<TrackingPage>(new TrackingPage(key.PageIndex), 100);
            },
            new PageCacheOptions { MaxCachedPages = 5, MaxConcurrentLoads = 2 });

        using (var lease = await coordinator.GetPageAsync(new PageCacheKey(chapterId, 0), ct))
        {
            Assert.Same(cachedPage, lease.Page);
        }

        var pending = coordinator.GetPageAsync(new PageCacheKey(chapterId, 1), ct);
        await inFlightStarted.Task.WaitAsync(ct);

        await coordinator.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => pending);
        Assert.True(inFlightCancelled);
        Assert.Equal(1, cachedPage.DisposeCount);
    }

    [Fact]
    public async Task GetPageAsync_LatePreloadReturningAfterCancellation_DisposesPageAndDoesNotCache()
    {
        var ct = TestContext.Current.CancellationToken;
        var chapterId = Guid.NewGuid();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseLoader = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var latePage = new TrackingPage(0);

        await using var coordinator = new PageCacheCoordinator<TrackingPage>(
            async (_, _) =>
            {
                started.TrySetResult();
                await releaseLoader.Task;
                return new LoadedPage<TrackingPage>(latePage, 64);
            },
            new PageCacheOptions { MaxCachedPages = 5, PreloadRadius = 0, MaxConcurrentLoads = 2 });

        coordinator.UpdatePreloadWindow(chapterId, currentPageIndex: 0, totalPages: 10);
        await started.Task.WaitAsync(ct);

        // Scrub away so page 0 preload is cancelled before the loader finishes.
        coordinator.UpdatePreloadWindow(chapterId, currentPageIndex: 5, totalPages: 10);

        // Now allow the loader to return a page without observing CancellationToken.
        releaseLoader.SetResult();

        await WaitUntilAsync(() => latePage.DisposeCount == 1, ct);

        Assert.Equal(1, latePage.DisposeCount);
        Assert.False(coordinator.TryGetCachedPage(new PageCacheKey(chapterId, 0), out _));
    }

    [Fact]
    public async Task PageLease_AcquireDuplicate_KeepsPageAliveAcrossEvictionUntilAllLeasesDisposed()
    {
        var ct = TestContext.Current.CancellationToken;
        var chapterId = Guid.NewGuid();
        var pages = new[] { new TrackingPage(0), new TrackingPage(1) };

        await using var coordinator = new PageCacheCoordinator<TrackingPage>(
            (key, _) => Task.FromResult(new LoadedPage<TrackingPage>(pages[key.PageIndex], 64)),
            new PageCacheOptions { MaxCachedPages = 1, PreloadRadius = 0, MaxConcurrentLoads = 1 });

        var primaryLease = await coordinator.GetPageAsync(new PageCacheKey(chapterId, 0), ct);
        var renderLease = primaryLease.AcquireDuplicate();

        // Evict page 0 from the 1-slot LRU cache by loading page 1.
        using (var page1Lease = await coordinator.GetPageAsync(new PageCacheKey(chapterId, 1), ct))
        {
            Assert.Same(pages[1], page1Lease.Page);
        }

        Assert.Equal(0, pages[0].DisposeCount);

        primaryLease.Dispose();
        Assert.Equal(0, pages[0].DisposeCount);
        Assert.Same(pages[0], renderLease.Page);

        renderLease.Dispose();
        Assert.Equal(1, pages[0].DisposeCount);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));

        while (!condition())
        {
            await Task.Delay(10, timeoutCts.Token);
        }
    }

    private sealed class TrackingPage(int id, Action? onDispose = null) : IDisposable
    {
        private int _disposeCount;

        public int Id { get; } = id;

        public int DisposeCount => Volatile.Read(ref _disposeCount);

        public void Dispose()
        {
            Interlocked.Increment(ref _disposeCount);
            onDispose?.Invoke();
        }
    }
}
