using System.Diagnostics.CodeAnalysis;

namespace Miharu.ReadingEngine.Caching;

/// <summary>
/// Coordinates bounded LRU page caching, deduplicated in-flight loading, lookahead preloading,
/// and stale-load cancellation during rapid page scrubbing.
/// </summary>
public sealed class PageCacheCoordinator<TPage> : IAsyncDisposable, IDisposable
    where TPage : IDisposable
{
    private readonly Func<PageCacheKey, CancellationToken, Task<LoadedPage<TPage>>> _pageLoader;
    private readonly PageCacheOptions _options;
    private readonly LruPageCache<TPage> _cache;
    private readonly SemaphoreSlim _concurrencyLimiter;

    private readonly Lock _gate = new();
    private readonly Dictionary<PageCacheKey, InFlightLoad> _inFlight = new();
    private readonly HashSet<PageCacheKey> _desiredPreloadKeys = new();

    private bool _disposed;
    private bool _limiterDisposed;

    /// <summary>
    /// Initializes a new instance of <see cref="PageCacheCoordinator{TPage}"/>.
    /// </summary>
    public PageCacheCoordinator(
        Func<PageCacheKey, CancellationToken, Task<LoadedPage<TPage>>> pageLoader,
        PageCacheOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pageLoader);

        var effectiveOptions = options ?? PageCacheOptions.Default;
        effectiveOptions.Validate();

        _pageLoader = pageLoader;
        _options = effectiveOptions;
        _cache = new LruPageCache<TPage>(effectiveOptions.MaxCachedPages, effectiveOptions.MaxMemoryBytes);
        _concurrencyLimiter = new SemaphoreSlim(effectiveOptions.MaxConcurrentLoads, effectiveOptions.MaxConcurrentLoads);
    }

    /// <summary>
    /// Gets the configuration options used by this coordinator.
    /// </summary>
    public PageCacheOptions Options => _options;

    /// <summary>
    /// Gets the number of pages currently stored in the LRU cache.
    /// </summary>
    public int CachedPageCount => _cache.Count;

    /// <summary>
    /// Gets the estimated total memory usage in bytes of pages currently stored in the LRU cache.
    /// </summary>
    public long CurrentMemoryBytes => _cache.CurrentMemoryBytes;

    /// <summary>
    /// Gets the number of page loads currently in flight.
    /// </summary>
    public int InFlightCount
    {
        get
        {
            lock (_gate)
            {
                return _inFlight.Count;
            }
        }
    }

    /// <summary>
    /// Synchronous fast path to acquire a ref-counted lease if the page is already cached.
    /// </summary>
    public bool TryGetCachedPage(PageCacheKey key, [NotNullWhen(true)] out PageLease<TPage>? lease) =>
        _cache.TryAcquire(key, out lease);

    /// <summary>
    /// Retrieves a ref-counted lease for the requested page, deduplicating concurrent loads for the same key.
    /// </summary>
    public Task<PageLease<TPage>> GetPageAsync(PageCacheKey key, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<PageLease<TPage>>(cancellationToken);
        }

        if (_cache.TryAcquire(key, out var cachedLease))
        {
            return Task.FromResult(cachedLease);
        }

        InFlightLoad? loadToStart = null;
        InFlightLoad activeLoad;
        DirectWaiter waiter;

        lock (_gate)
        {
            if (_disposed)
            {
                return Task.FromException<PageLease<TPage>>(new ObjectDisposedException(nameof(PageCacheCoordinator<TPage>)));
            }

            if (_cache.TryAcquire(key, out cachedLease))
            {
                return Task.FromResult(cachedLease);
            }

            if (!_inFlight.TryGetValue(key, out var load) || load.Cts.IsCancellationRequested)
            {
                load = new InFlightLoad(key, isPreloadOnly: false);
                _inFlight[key] = load;
                loadToStart = load;
            }
            else
            {
                load.IsPreloadOnly = false;
            }

            activeLoad = load;
            waiter = new DirectWaiter(cancellationToken);
            load.Waiters.Add(waiter);
        }

        if (cancellationToken.CanBeCanceled)
        {
            waiter.Registration = cancellationToken.Register(
                static state =>
                {
                    var (coordinator, targetLoad, targetWaiter) =
                        ((PageCacheCoordinator<TPage>, InFlightLoad, DirectWaiter))state!;
                    coordinator.OnWaiterCancelled(targetLoad, targetWaiter);
                },
                (this, activeLoad, waiter));

            if (waiter.Tcs.Task.IsCompleted)
            {
                waiter.Registration.Dispose();
            }
        }

        if (loadToStart is not null)
        {
            loadToStart.CompletionTask = RunLoadAsync(loadToStart);
        }

        return waiter.Tcs.Task;
    }

    /// <summary>
    /// Updates the preload window around <paramref name="currentPageIndex"/> for a chapter,
    /// cancelling stale preload-only loads outside the new window.
    /// </summary>
    public void UpdatePreloadWindow(
        Guid chapterId,
        int currentPageIndex,
        int totalPages,
        IReadOnlyList<PageCacheKey>? additionalKeys = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(totalPages);

        if (totalPages == 0)
        {
            UpdatePreloadWindow(additionalKeys ?? []);
            return;
        }

        var clampedCurrent = Math.Clamp(currentPageIndex, 0, totalPages - 1);
        var radius = _options.PreloadRadius;
        var desired = new List<PageCacheKey>((radius * 2) + 1 + (additionalKeys?.Count ?? 0))
        {
            new(chapterId, clampedCurrent)
        };

        for (var offset = 1; offset <= radius; offset++)
        {
            var next = clampedCurrent + offset;
            if (next < totalPages)
            {
                desired.Add(new PageCacheKey(chapterId, next));
            }

            var prev = clampedCurrent - offset;
            if (prev >= 0)
            {
                desired.Add(new PageCacheKey(chapterId, prev));
            }
        }

        if (additionalKeys is not null)
        {
            for (var i = 0; i < additionalKeys.Count; i++)
            {
                desired.Add(additionalKeys[i]);
            }
        }

        UpdatePreloadWindow(desired);
    }

    /// <summary>
    /// Replaces the active preload window with the priority-ordered <paramref name="desiredKeys"/>,
    /// cancelling stale preload-only loads and scheduling missing pages.
    /// </summary>
    public void UpdatePreloadWindow(IReadOnlyList<PageCacheKey> desiredKeys)
    {
        ArgumentNullException.ThrowIfNull(desiredKeys);

        List<InFlightLoad>? staleLoads = null;
        List<InFlightLoad>? loadsToStart = null;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _desiredPreloadKeys.Clear();
            foreach (var key in desiredKeys)
            {
                _desiredPreloadKeys.Add(key);
            }

            foreach (var (key, load) in _inFlight)
            {
                if (load.IsPreloadOnly && load.Waiters.Count == 0 && !_desiredPreloadKeys.Contains(key))
                {
                    staleLoads ??= [];
                    staleLoads.Add(load);
                }
            }

            if (staleLoads is not null)
            {
                foreach (var stale in staleLoads)
                {
                    _inFlight.Remove(stale.Key);
                }
            }

            foreach (var key in desiredKeys)
            {
                if (_cache.Contains(key) || _inFlight.ContainsKey(key))
                {
                    continue;
                }

                var load = new InFlightLoad(key, isPreloadOnly: true);
                _inFlight[key] = load;
                loadsToStart ??= [];
                loadsToStart.Add(load);
            }
        }

        if (staleLoads is not null)
        {
            foreach (var stale in staleLoads)
            {
                stale.CancelSafe();
            }
        }

        if (loadsToStart is not null)
        {
            foreach (var load in loadsToStart)
            {
                load.CompletionTask = RunLoadAsync(load);
            }
        }
    }

    /// <summary>
    /// Cancels all in-flight preload-only loads and clears cached pages. Active direct waiters are not cancelled.
    /// </summary>
    public void Clear()
    {
        List<InFlightLoad>? preloadsToCancel = null;

        lock (_gate)
        {
            _desiredPreloadKeys.Clear();

            foreach (var load in _inFlight.Values)
            {
                if (load.IsPreloadOnly && load.Waiters.Count == 0)
                {
                    preloadsToCancel ??= [];
                    preloadsToCancel.Add(load);
                }
            }

            if (preloadsToCancel is not null)
            {
                foreach (var load in preloadsToCancel)
                {
                    _inFlight.Remove(load.Key);
                }
            }
        }

        if (preloadsToCancel is not null)
        {
            foreach (var load in preloadsToCancel)
            {
                load.CancelSafe();
            }
        }

        _cache.Clear();
    }

    /// <summary>
    /// Cancels all in-flight loads, disposes the LRU cache, and releases coordinator resources.
    /// </summary>
    public void Dispose()
    {
        var (loadsToCancel, waitersToFail) = BeginDispose();

        FailWaitersWithDisposed(waitersToFail);

        if (loadsToCancel is not null)
        {
            foreach (var load in loadsToCancel)
            {
                load.CancelSafe();
            }
        }

        _cache.Dispose();

        lock (_gate)
        {
            if (!_limiterDisposed)
            {
                _limiterDisposed = true;
                _concurrencyLimiter.Dispose();
            }
        }
    }

    /// <summary>
    /// Cancels all in-flight loads, awaits their cleanup, disposes the LRU cache, and releases coordinator resources.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        var (loadsToCancel, waitersToFail) = BeginDispose();

        FailWaitersWithDisposed(waitersToFail);

        if (loadsToCancel is not null)
        {
            var pendingTasks = new List<Task>(loadsToCancel.Count);
            foreach (var load in loadsToCancel)
            {
                load.CancelSafe();
                pendingTasks.Add(load.CompletionTask);
            }

            try
            {
                await Task.WhenAll(pendingTasks).ConfigureAwait(false);
            }
            catch
            {
                // Expected cancellation or load failure during shutdown; ensure cleanup completes.
            }

            foreach (var load in loadsToCancel)
            {
                load.DisposeCtsSafe();
            }
        }

        _cache.Dispose();

        lock (_gate)
        {
            if (!_limiterDisposed)
            {
                _limiterDisposed = true;
                _concurrencyLimiter.Dispose();
            }
        }
    }

    private (List<InFlightLoad>? Loads, List<DirectWaiter>? Waiters) BeginDispose()
    {
        List<InFlightLoad>? loads = null;
        List<DirectWaiter>? waiters = null;

        lock (_gate)
        {
            if (_disposed)
            {
                return (null, null);
            }

            _disposed = true;
            _desiredPreloadKeys.Clear();

            if (_inFlight.Count > 0)
            {
                loads = new List<InFlightLoad>(_inFlight.Values);
                foreach (var load in loads)
                {
                    if (load.Waiters.Count > 0)
                    {
                        waiters ??= [];
                        waiters.AddRange(load.Waiters);
                        load.Waiters.Clear();
                    }
                }

                _inFlight.Clear();
            }
        }

        return (loads, waiters);
    }

    private void OnWaiterCancelled(InFlightLoad load, DirectWaiter waiter)
    {
        var shouldCancelLoad = false;

        lock (_gate)
        {
            load.Waiters.Remove(waiter);

            if (load.Waiters.Count == 0 && _inFlight.TryGetValue(load.Key, out var current) && ReferenceEquals(current, load))
            {
                if (_desiredPreloadKeys.Contains(load.Key))
                {
                    load.IsPreloadOnly = true;
                }
                else
                {
                    _inFlight.Remove(load.Key);
                    shouldCancelLoad = true;
                }
            }
        }

        waiter.Tcs.TrySetCanceled(waiter.CancellationToken);
        waiter.Registration.Dispose();

        if (shouldCancelLoad)
        {
            load.CancelSafe();
        }
    }

    private async Task RunLoadAsync(InFlightLoad load)
    {
        var acquiredSlot = false;
        var token = load.Token;

        try
        {
            await _concurrencyLimiter.WaitAsync(token).ConfigureAwait(false);
            acquiredSlot = true;

            token.ThrowIfCancellationRequested();

            var loaded = await _pageLoader(load.Key, token).ConfigureAwait(false);
            if (loaded.Page is null)
            {
                throw new InvalidOperationException($"Page loader returned a null page for key {load.Key}.");
            }

            List<DirectWaiter>? waiters = null;
            PageLease<TPage>? pinnedLease = null;
            var discard = false;
            var disposedDuringLoad = false;

            lock (_gate)
            {
                if (_inFlight.TryGetValue(load.Key, out var current) && ReferenceEquals(current, load))
                {
                    _inFlight.Remove(load.Key);
                }

                if (load.Waiters.Count > 0)
                {
                    waiters = [.. load.Waiters];
                    load.Waiters.Clear();
                }

                if (_disposed)
                {
                    discard = true;
                    disposedDuringLoad = true;
                }
                else if (token.IsCancellationRequested)
                {
                    discard = true;
                }
                else
                {
                    if (waiters is not null)
                    {
                        pinnedLease = _cache.AddOrUpdateAndAcquire(load.Key, loaded.Page, loaded.EstimatedSizeBytes);
                    }
                    else
                    {
                        _cache.AddOrUpdate(load.Key, loaded.Page, loaded.EstimatedSizeBytes);
                    }
                }
            }

            if (discard)
            {
                loaded.Page.Dispose();

                if (waiters is not null)
                {
                    if (disposedDuringLoad)
                    {
                        FailWaitersWithDisposed(waiters);
                    }
                    else
                    {
                        CancelWaiters(waiters, token);
                    }
                }

                return;
            }

            if (waiters is not null && pinnedLease is not null)
            {
                using (pinnedLease)
                {
                    foreach (var waiter in waiters)
                    {
                        waiter.Registration.Dispose();
                        var duplicate = pinnedLease.AcquireDuplicate();
                        if (!waiter.Tcs.TrySetResult(duplicate))
                        {
                            duplicate.Dispose();
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException oce)
        {
            var waiters = RemoveAndDrainWaiters(load);
            if (waiters is not null)
            {
                CancelWaiters(waiters, oce.CancellationToken);
            }
        }
        catch (Exception ex)
        {
            var waiters = RemoveAndDrainWaiters(load);
            if (waiters is not null)
            {
                foreach (var waiter in waiters)
                {
                    waiter.Registration.Dispose();
                    waiter.Tcs.TrySetException(ex);
                }
            }
        }
        finally
        {
            load.DisposeCtsSafe();

            if (acquiredSlot)
            {
                try
                {
                    _concurrencyLimiter.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Coordinator disposed concurrently with task unwinding.
                }
            }
        }
    }

    private List<DirectWaiter>? RemoveAndDrainWaiters(InFlightLoad load)
    {
        lock (_gate)
        {
            if (_inFlight.TryGetValue(load.Key, out var current) && ReferenceEquals(current, load))
            {
                _inFlight.Remove(load.Key);
            }

            if (load.Waiters.Count == 0)
            {
                return null;
            }

            var snapshot = new List<DirectWaiter>(load.Waiters);
            load.Waiters.Clear();
            return snapshot;
        }
    }

    private static void CancelWaiters(List<DirectWaiter> waiters, CancellationToken fallbackToken)
    {
        foreach (var waiter in waiters)
        {
            waiter.Registration.Dispose();
            var token = waiter.CancellationToken.IsCancellationRequested ? waiter.CancellationToken : fallbackToken;
            waiter.Tcs.TrySetCanceled(token);
        }
    }

    private static void FailWaitersWithDisposed(List<DirectWaiter>? waiters)
    {
        if (waiters is null)
        {
            return;
        }

        foreach (var waiter in waiters)
        {
            waiter.Registration.Dispose();
            waiter.Tcs.TrySetException(new ObjectDisposedException(nameof(PageCacheCoordinator<TPage>)));
        }
    }

    private sealed class DirectWaiter(CancellationToken cancellationToken)
    {
        public CancellationToken CancellationToken { get; } = cancellationToken;

        public TaskCompletionSource<PageLease<TPage>> Tcs { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationTokenRegistration Registration { get; set; }
    }

    private sealed class InFlightLoad
    {
        private int _ctsDisposed;

        public InFlightLoad(PageCacheKey key, bool isPreloadOnly)
        {
            Key = key;
            IsPreloadOnly = isPreloadOnly;
            Cts = new CancellationTokenSource();
            Token = Cts.Token;
        }

        public PageCacheKey Key { get; }

        public CancellationTokenSource Cts { get; }

        public CancellationToken Token { get; }

        public bool IsPreloadOnly { get; set; }

        public List<DirectWaiter> Waiters { get; } = [];

        public Task CompletionTask { get; set; } = Task.CompletedTask;

        public void CancelSafe()
        {
            if (Volatile.Read(ref _ctsDisposed) != 0)
            {
                return;
            }

            try
            {
                Cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void DisposeCtsSafe()
        {
            if (Interlocked.Exchange(ref _ctsDisposed, 1) == 0)
            {
                Cts.Dispose();
            }
        }
    }
}
