using System.Collections.Concurrent;
using System.Globalization;
using Miharu.Core.Downloads;

namespace Miharu.Infrastructure.Downloads;

/// <summary>
/// Event payload emitted whenever a download job's state, metadata, or live speed changes.
/// </summary>
public sealed record DownloadJobUpdateEventArgs(DownloadJob Job, double BytesPerSecond);

/// <summary>
/// Coordinates persistent download jobs across hybrid providers (native C# Pixiv,
/// <c>gallery-dl.exe</c> for Hitomi.la/generic sites, and Brief #20 MangaDex seam)
/// with live dynamic global concurrency (<c>1–8</c>), polite per-domain caps (<c>2</c> max/host),
/// crash recovery (<c>Downloading/Packaging -&gt; Paused</c>), and deterministic cleanup.
/// </summary>
public sealed class DownloadQueueService : IDisposable
{
    public const int MaxPerDomainConcurrency = 2;
    private static readonly TimeSpan ProgressPersistInterval = TimeSpan.FromSeconds(2);

    private readonly IDownloadQueueRepository _repository;
    private readonly IReadOnlyList<IDownloadSourceHandler> _handlers;
    private readonly IDownloadPostProcessor _postProcessor;
    private readonly Func<DownloadRuntimeSettings> _getSettings;
    private readonly string _stagingRootDirectory;

    private readonly Lock _stateLock = new();
    private readonly Dictionary<Guid, DownloadJob> _jobs = new();
    private readonly Dictionary<Guid, double> _liveSpeeds = new();
    private readonly Dictionary<Guid, CancellationTokenSource> _activeJobCts = new();
    private readonly Dictionary<Guid, Task> _activeJobTasks = new();
    private readonly Dictionary<string, int> _activeDomainCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<Guid> _pauseRequested = [];
    private readonly HashSet<Guid> _cancelRequested = [];
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _lastProgressPersistUtc = new();

    private readonly SemaphoreSlim _schedulerWakeSignal = new(0, 1);
    private readonly SemaphoreSlim _persistGate = new(1, 1);
    private readonly CancellationTokenSource _shutdownCts = new();
    private int _wakePending;
    private Task? _schedulerTask;
    private bool _initialized;
    private bool _isShuttingDown;
    private bool _disposed;

    public DownloadQueueService(
        IDownloadQueueRepository repository,
        IEnumerable<IDownloadSourceHandler> handlers,
        IDownloadPostProcessor postProcessor,
        Func<DownloadRuntimeSettings> getSettings,
        string? stagingRootDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(handlers);
        ArgumentNullException.ThrowIfNull(postProcessor);
        ArgumentNullException.ThrowIfNull(getSettings);

        _repository = repository;
        _handlers = [.. handlers];
        _postProcessor = postProcessor;
        _getSettings = getSettings;
        _stagingRootDirectory = string.IsNullOrWhiteSpace(stagingRootDirectory)
            ? GetDefaultStagingRootDirectory()
            : Path.GetFullPath(stagingRootDirectory);
    }

    public event EventHandler<DownloadJobUpdateEventArgs>? JobUpdated;
    public event EventHandler? JobsChanged;
    public event EventHandler<DownloadJob>? JobCompleted;
    public event EventHandler<DownloadJob>? JobFailed;

    public string StagingRootDirectory => _stagingRootDirectory;

    public static string GetDefaultStagingRootDirectory()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Miharu", "downloads-staging");
    }

    /// <summary>
    /// Runs startup crash recovery (<c>Downloading</c>/<c>Packaging</c> -&gt; <c>Paused</c>),
    /// loads persisted jobs from SQLite, and starts the background concurrency scheduler.
    /// </summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        await _repository.TransitionInterruptedJobsToPausedAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<DownloadJob> persisted = await _repository.GetAllJobsAsync(cancellationToken).ConfigureAwait(false);

        lock (_stateLock)
        {
            if (_initialized || _disposed)
            {
                return;
            }

            _jobs.Clear();
            _liveSpeeds.Clear();
            foreach (DownloadJob job in persisted)
            {
                _jobs[job.Id] = job;
            }

            _initialized = true;
            _schedulerTask = Task.Run(RunSchedulerLoopAsync, CancellationToken.None);
        }

        RaiseJobsChanged();
        SignalScheduler();
    }

    /// <summary>
    /// Notifies the scheduler that runtime concurrency settings changed so any newly available slots fill immediately.
    /// </summary>
    public void NotifySettingsChanged() => SignalScheduler();

    public IReadOnlyList<DownloadJob> GetJobsSnapshot()
    {
        lock (_stateLock)
        {
            return _jobs.Values
                .OrderByDescending(static j => j.CreatedAtUtc)
                .ToList();
        }
    }

    public double GetLiveSpeed(Guid jobId)
    {
        lock (_stateLock)
        {
            return _liveSpeeds.TryGetValue(jobId, out double speed) ? speed : 0.0;
        }
    }

    public int GetActiveDownloadCount()
    {
        lock (_stateLock)
        {
            int count = 0;
            foreach (DownloadJob job in _jobs.Values)
            {
                if (job.Status is DownloadJobStatus.Queued or DownloadJobStatus.Downloading or DownloadJobStatus.Packaging)
                {
                    count++;
                }
            }

            return count;
        }
    }

    public bool HasActiveGalleryDlJobs()
    {
        lock (_stateLock)
        {
            foreach (DownloadJob job in _jobs.Values)
            {
                if (job.SourceKind is DownloadSourceKind.Hitomi or DownloadSourceKind.GalleryDl &&
                    job.Status == DownloadJobStatus.Downloading)
                {
                    return true;
                }
            }

            return false;
        }
    }

    public DownloadJob? FindActiveJobByUrl(string canonicalUrl)
    {
        if (string.IsNullOrWhiteSpace(canonicalUrl))
        {
            return null;
        }

        lock (_stateLock)
        {
            foreach (DownloadJob job in _jobs.Values)
            {
                if (string.Equals(job.SourceUrl, canonicalUrl, StringComparison.OrdinalIgnoreCase) &&
                    job.Status is DownloadJobStatus.Queued or DownloadJobStatus.Downloading or DownloadJobStatus.Paused or DownloadJobStatus.Packaging)
                {
                    return job;
                }
            }

            return null;
        }
    }

    public DownloadJobStatus? GetPixivArtworkStatus(long artworkId)
    {
        if (artworkId <= 0)
        {
            return null;
        }

        string idText = artworkId.ToString(CultureInfo.InvariantCulture);
        string canonicalUrl = $"https://www.pixiv.net/artworks/{idText}";

        lock (_stateLock)
        {
            DownloadJob? best = null;
            foreach (DownloadJob job in _jobs.Values)
            {
                if (job.SourceKind != DownloadSourceKind.Pixiv)
                {
                    continue;
                }

                bool matches = string.Equals(job.ExternalItemId, idText, StringComparison.Ordinal) ||
                               string.Equals(job.SourceUrl, canonicalUrl, StringComparison.OrdinalIgnoreCase);
                if (!matches)
                {
                    continue;
                }

                if (best is null || GetStatusPriority(job.Status) > GetStatusPriority(best.Status) ||
                    (GetStatusPriority(job.Status) == GetStatusPriority(best.Status) && job.UpdatedAtUtc > best.UpdatedAtUtc))
                {
                    best = job;
                }
            }

            return best?.Status;
        }
    }

    public DownloadJobStatus? GetMangaDexChapterStatus(string chapterId)
    {
        if (string.IsNullOrWhiteSpace(chapterId))
        {
            return null;
        }

        string trimmedId = chapterId.Trim();
        string canonical = $"https://mangadex.org/chapter/{trimmedId}";

        lock (_stateLock)
        {
            DownloadJob? best = null;
            foreach (DownloadJob job in _jobs.Values)
            {
                if (job.SourceKind != DownloadSourceKind.MangaDex)
                {
                    continue;
                }

                bool matches =
                    string.Equals(job.ExternalItemId, trimmedId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(job.SourceUrl, canonical, StringComparison.OrdinalIgnoreCase);
                if (!matches)
                {
                    continue;
                }

                if (best is null || GetStatusPriority(job.Status) > GetStatusPriority(best.Status) ||
                    (GetStatusPriority(job.Status) == GetStatusPriority(best.Status) && job.UpdatedAtUtc > best.UpdatedAtUtc))
                {
                    best = job;
                }
            }

            return best?.Status;
        }
    }

    /// <summary>
    /// Enqueues a newly classified download job, persists it to SQLite, and wakes the concurrency scheduler.
    /// Returns the existing active job if an identical unfinished URL is already in the queue.
    /// </summary>
    public async Task<(DownloadJob Job, bool WasAlreadyActive)> EnqueueAsync(
        ClassifiedDownloadUrl classified,
        string? titleOverride = null,
        string? artistOverride = null,
        int? totalPagesOverride = null,
        IReadOnlyList<string>? tagsOverride = null,
        string? chapterLabelOverride = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(classified);

        DownloadJob? existing = FindActiveJobByUrl(classified.CanonicalUrl);
        if (existing is not null)
        {
            return (existing, true);
        }

        Guid id = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string workingDirectory = Path.Combine(_stagingRootDirectory, id.ToString("N"));

        var job = new DownloadJob(
            Id: id,
            SourceKind: classified.SourceKind,
            SourceUrl: classified.CanonicalUrl,
            Title: string.IsNullOrWhiteSpace(titleOverride) ? classified.InitialTitle : titleOverride.Trim(),
            Artist: string.IsNullOrWhiteSpace(artistOverride) ? null : artistOverride.Trim(),
            Tags: tagsOverride ?? [],
            ThumbnailPath: null,
            WorkingDirectory: workingDirectory,
            OutputPath: null,
            Status: DownloadJobStatus.Queued,
            TotalPages: Math.Max(0, totalPagesOverride ?? 0),
            CompletedPages: 0,
            DownloadedBytes: 0,
            ErrorMessage: null,
            CreatedAtUtc: now,
            UpdatedAtUtc: now,
            CompletedAtUtc: null,
            ExternalItemId: classified.ExternalItemId,
            ChapterLabel: string.IsNullOrWhiteSpace(chapterLabelOverride) ? null : chapterLabelOverride.Trim(),
            SiteName: classified.SiteName,
            Summary: null);

        await _repository.InsertJobAsync(job, cancellationToken).ConfigureAwait(false);

        lock (_stateLock)
        {
            _jobs[job.Id] = job;
            _liveSpeeds[job.Id] = 0.0;
        }

        RaiseJobUpdated(job, 0.0);
        RaiseJobsChanged();
        SignalScheduler();

        return (job, false);
    }

    public async Task PauseAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        DownloadJob? immediatePaused = null;
        CancellationTokenSource? ctsToCancel = null;

        lock (_stateLock)
        {
            if (!_jobs.TryGetValue(jobId, out DownloadJob? current))
            {
                return;
            }

            if (current.Status == DownloadJobStatus.Queued)
            {
                immediatePaused = current with
                {
                    Status = DownloadJobStatus.Paused,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                };
                _jobs[jobId] = immediatePaused;
                _liveSpeeds[jobId] = 0.0;
            }
            else if (current.Status is DownloadJobStatus.Downloading or DownloadJobStatus.Packaging)
            {
                _pauseRequested.Add(jobId);
                _activeJobCts.TryGetValue(jobId, out ctsToCancel);
            }
        }

        if (immediatePaused is not null)
        {
            await _repository.UpdateJobAsync(immediatePaused, cancellationToken).ConfigureAwait(false);
            RaiseJobUpdated(immediatePaused, 0.0);
            RaiseJobsChanged();
            return;
        }

        if (ctsToCancel is not null)
        {
            try
            {
                ctsToCancel.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Worker already finished.
            }
        }
    }

    public async Task ResumeAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        DownloadJob? updated = null;
        lock (_stateLock)
        {
            if (!_jobs.TryGetValue(jobId, out DownloadJob? current) || current.Status != DownloadJobStatus.Paused)
            {
                return;
            }

            _pauseRequested.Remove(jobId);
            _cancelRequested.Remove(jobId);
            updated = current with
            {
                Status = DownloadJobStatus.Queued,
                ErrorMessage = null,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };
            _jobs[jobId] = updated;
            _liveSpeeds[jobId] = 0.0;
        }

        if (updated is not null)
        {
            await _repository.UpdateJobAsync(updated, cancellationToken).ConfigureAwait(false);
            RaiseJobUpdated(updated, 0.0);
            RaiseJobsChanged();
            SignalScheduler();
        }
    }

    public async Task<bool> MoveToTopAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        DownloadJob? updated = null;
        lock (_stateLock)
        {
            if (!_jobs.TryGetValue(jobId, out DownloadJob? current) ||
                current.Status is not (DownloadJobStatus.Queued or DownloadJobStatus.Paused))
            {
                return false;
            }

            int maxPriority = 0;
            foreach (DownloadJob job in _jobs.Values)
            {
                if (job.QueuePriority > maxPriority)
                {
                    maxPriority = job.QueuePriority;
                }
            }

            int nextPriority = maxPriority + 1;
            updated = current with
            {
                QueuePriority = nextPriority,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };
            _jobs[jobId] = updated;
        }

        await _repository.UpdateJobPriorityAsync(updated.Id, updated.QueuePriority, updated.UpdatedAtUtc, cancellationToken).ConfigureAwait(false);
        RaiseJobUpdated(updated, 0.0);
        RaiseJobsChanged();
        SignalScheduler();
        return true;
    }

    public async Task RetryAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        DownloadJob? updated = null;
        lock (_stateLock)
        {
            if (!_jobs.TryGetValue(jobId, out DownloadJob? current) || current.Status != DownloadJobStatus.Failed)
            {
                return;
            }

            _pauseRequested.Remove(jobId);
            _cancelRequested.Remove(jobId);
            updated = current with
            {
                Status = DownloadJobStatus.Queued,
                ErrorMessage = null,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };
            _jobs[jobId] = updated;
            _liveSpeeds[jobId] = 0.0;
        }

        if (updated is not null)
        {
            await _repository.UpdateJobAsync(updated, cancellationToken).ConfigureAwait(false);
            RaiseJobUpdated(updated, 0.0);
            RaiseJobsChanged();
            SignalScheduler();
        }
    }

    public async Task PauseAllAsync(CancellationToken cancellationToken = default)
    {
        List<Guid> targetIds;
        lock (_stateLock)
        {
            targetIds = _jobs.Values
                .Where(static j => j.Status is DownloadJobStatus.Queued or DownloadJobStatus.Downloading)
                .Select(static j => j.Id)
                .ToList();
        }

        foreach (Guid id in targetIds)
        {
            await PauseAsync(id, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task ResumeAllAsync(CancellationToken cancellationToken = default)
    {
        List<Guid> targetIds;
        lock (_stateLock)
        {
            targetIds = _jobs.Values
                .Where(static j => j.Status == DownloadJobStatus.Paused)
                .Select(static j => j.Id)
                .ToList();
        }

        foreach (Guid id in targetIds)
        {
            await ResumeAsync(id, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Cancels an active/unfinished job (removing its staging directory) or removes a completed job
    /// from history. Never deletes already-completed output files unless <paramref name="deleteCompletedOutputFiles"/>
    /// is explicitly <see langword="true"/>.
    /// </summary>
    public async Task CancelOrRemoveAsync(
        Guid jobId,
        bool deleteCompletedOutputFiles = false,
        CancellationToken cancellationToken = default)
    {
        DownloadJob? job;
        CancellationTokenSource? activeCts = null;
        Task? activeTask = null;

        lock (_stateLock)
        {
            if (!_jobs.TryGetValue(jobId, out job))
            {
                return;
            }

            _cancelRequested.Add(jobId);
            _pauseRequested.Remove(jobId);
            _activeJobCts.TryGetValue(jobId, out activeCts);
            _activeJobTasks.TryGetValue(jobId, out activeTask);
        }

        if (activeCts is not null)
        {
            try
            {
                activeCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Ignore race.
            }
        }

        if (activeTask is not null)
        {
            try
            {
                await activeTask.WaitAsync(TimeSpan.FromSeconds(4), cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort wait for process/stream shutdown before deleting staging folder.
            }
        }

        lock (_stateLock)
        {
            _jobs.Remove(jobId);
            _liveSpeeds.Remove(jobId);
            _pauseRequested.Remove(jobId);
            _cancelRequested.Remove(jobId);
        }

        _lastProgressPersistUtc.TryRemove(jobId, out _);

        await _repository.DeleteJobAsync(jobId, cancellationToken).ConfigureAwait(false);
        DownloadThumbnailHelper.TryDeleteThumbnail(job.ThumbnailPath);

        if (job.Status != DownloadJobStatus.Completed)
        {
            TryDeleteDirectory(job.WorkingDirectory);
        }
        else if (deleteCompletedOutputFiles && !string.IsNullOrWhiteSpace(job.OutputPath))
        {
            TryDeleteCompletedOutput(job.OutputPath);
        }

        RaiseJobsChanged();
        SignalScheduler();
    }

    /// <summary>
    /// Removes all <see cref="DownloadJobStatus.Completed"/> jobs from history and cleans up cached thumbnails.
    /// Never deletes final downloaded files on disk.
    /// </summary>
    public async Task<int> ClearCompletedAsync(CancellationToken cancellationToken = default)
    {
        List<DownloadJob> completedJobs;
        lock (_stateLock)
        {
            completedJobs = _jobs.Values
                .Where(static j => j.Status == DownloadJobStatus.Completed)
                .ToList();

            foreach (DownloadJob job in completedJobs)
            {
                _jobs.Remove(job.Id);
                _liveSpeeds.Remove(job.Id);
                _lastProgressPersistUtc.TryRemove(job.Id, out _);
            }
        }

        if (completedJobs.Count == 0)
        {
            return 0;
        }

        int deleted = await _repository.DeleteCompletedJobsAsync(cancellationToken).ConfigureAwait(false);
        foreach (DownloadJob job in completedJobs)
        {
            DownloadThumbnailHelper.TryDeleteThumbnail(job.ThumbnailPath);
        }

        RaiseJobsChanged();
        return deleted;
    }

    /// <summary>
    /// Cleanly terminates active download workers and child processes on app shutdown,
    /// persisting interrupted jobs as <see cref="DownloadJobStatus.Paused"/> with staging intact.
    /// </summary>
    public async Task ShutdownAsync()
    {
        List<CancellationTokenSource> activeCtsList;
        List<Task> tasksToWait;

        lock (_stateLock)
        {
            if (_isShuttingDown)
            {
                return;
            }

            _isShuttingDown = true;
            foreach (Guid activeId in _activeJobCts.Keys)
            {
                _pauseRequested.Add(activeId);
            }

            activeCtsList = [.. _activeJobCts.Values];
            tasksToWait = [.. _activeJobTasks.Values];
            if (_schedulerTask is not null)
            {
                tasksToWait.Add(_schedulerTask);
            }
        }

        try
        {
            _shutdownCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Ignore.
        }

        foreach (CancellationTokenSource cts in activeCtsList)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Ignore.
            }
        }

        if (tasksToWait.Count > 0)
        {
            try
            {
                await Task.WhenAll(tasksToWait).WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort graceful shutdown window.
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            ShutdownAsync().GetAwaiter().GetResult();
        }
        catch
        {
            // Ignore shutdown errors during Dispose.
        }

        _shutdownCts.Dispose();
        _schedulerWakeSignal.Dispose();
        _persistGate.Dispose();
    }

    private async Task RunSchedulerLoopAsync()
    {
        try
        {
            while (!_shutdownCts.IsCancellationRequested)
            {
                await _schedulerWakeSignal.WaitAsync(_shutdownCts.Token).ConfigureAwait(false);
                Interlocked.Exchange(ref _wakePending, 0);

                DispatchAvailableJobs();
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    private void DispatchAvailableJobs()
    {
        int maxConcurrent = Math.Clamp(_getSettings().MaxConcurrentDownloads, 1, 8);
        int perDomainCap = Math.Min(MaxPerDomainConcurrency, maxConcurrent);

        var toStart = new List<(DownloadJob Job, string DomainKey, CancellationTokenSource Cts)>();

        lock (_stateLock)
        {
            if (_isShuttingDown || _disposed)
            {
                return;
            }

            if (_activeJobCts.Count >= maxConcurrent)
            {
                return;
            }

            List<DownloadJob> queuedJobs = _jobs.Values
                .Where(static j => j.Status == DownloadJobStatus.Queued)
                .OrderByDescending(static j => j.QueuePriority)
                .ThenBy(static j => j.CreatedAtUtc)
                .ToList();

            foreach (DownloadJob queued in queuedJobs)
            {
                if (_activeJobCts.Count >= maxConcurrent)
                {
                    break;
                }

                string domainKey = DownloadUrlClassifier.GetRateLimitDomainKey(queued.SourceKind, queued.SourceUrl);
                _activeDomainCounts.TryGetValue(domainKey, out int domainCount);
                if (domainCount >= perDomainCap)
                {
                    continue;
                }

                DownloadJob starting = queued with
                {
                    Status = DownloadJobStatus.Downloading,
                    ErrorMessage = null,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                };

                var jobCts = CancellationTokenSource.CreateLinkedTokenSource(_shutdownCts.Token);
                _jobs[starting.Id] = starting;
                _liveSpeeds[starting.Id] = 0.0;
                _activeJobCts[starting.Id] = jobCts;
                _activeDomainCounts[domainKey] = domainCount + 1;
                _pauseRequested.Remove(starting.Id);

                toStart.Add((starting, domainKey, jobCts));
            }
        }

        foreach ((DownloadJob job, string domainKey, CancellationTokenSource cts) in toStart)
        {
            Task workerTask = Task.Run(() => ExecuteJobAsync(job, domainKey, cts), CancellationToken.None);
            lock (_stateLock)
            {
                _activeJobTasks[job.Id] = workerTask;
            }
        }
    }

    private async Task ExecuteJobAsync(DownloadJob initialJob, string domainKey, CancellationTokenSource jobCts)
    {
        DownloadJob current = initialJob;

        try
        {
            await _repository.UpdateJobAsync(current, CancellationToken.None).ConfigureAwait(false);
            RaiseJobUpdated(current, 0.0);
            RaiseJobsChanged();

            IDownloadSourceHandler? handler = _handlers.FirstOrDefault(h => h.CanHandle(current.SourceKind));
            if (handler is null)
            {
                throw new NotSupportedException($"No download handler is registered for {current.SourceKind}.");
            }

            var callbacks = new DownloadExecutionCallbacks(
                OnMetadataResolved: update => HandleMetadataResolved(current.Id, update),
                OnThumbnailAvailable: thumbPath => HandleThumbnailAvailable(current.Id, thumbPath),
                OnProgress: progress => HandleProgressUpdate(current.Id, progress));

            DownloadSourceExecutionResult downloadResult = await handler
                .DownloadToStagingAsync(current, current.WorkingDirectory, callbacks, jobCts.Token)
                .ConfigureAwait(false);

            jobCts.Token.ThrowIfCancellationRequested();

            // Refresh latest job state before packaging.
            lock (_stateLock)
            {
                if (_jobs.TryGetValue(current.Id, out DownloadJob? latest))
                {
                    current = latest;
                }

                current = current with
                {
                    Title = !string.IsNullOrWhiteSpace(downloadResult.Title) ? downloadResult.Title : current.Title,
                    Artist = !string.IsNullOrWhiteSpace(downloadResult.Artist) ? downloadResult.Artist : current.Artist,
                    Tags = downloadResult.Tags.Count > 0 ? downloadResult.Tags : current.Tags,
                    ExternalItemId = !string.IsNullOrWhiteSpace(downloadResult.ExternalItemId) ? downloadResult.ExternalItemId : current.ExternalItemId,
                    ChapterLabel = !string.IsNullOrWhiteSpace(downloadResult.ChapterLabel) ? downloadResult.ChapterLabel : current.ChapterLabel,
                    SiteName = !string.IsNullOrWhiteSpace(downloadResult.SiteName) ? downloadResult.SiteName : current.SiteName,
                    Summary = !string.IsNullOrWhiteSpace(downloadResult.Summary) ? downloadResult.Summary : current.Summary,
                    CompletedPages = downloadResult.StagedFiles.Count,
                    TotalPages = Math.Max(current.TotalPages, downloadResult.StagedFiles.Count),
                    Status = DownloadJobStatus.Packaging,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                };

                _jobs[current.Id] = current;
                _liveSpeeds[current.Id] = 0.0;
            }

            await PersistJobOrderedAsync(current).ConfigureAwait(false);
            RaiseJobUpdated(current, 0.0);

            DownloadPostProcessOptions postOptions = _getSettings().ToPostProcessOptions(current.SourceKind);
            string outputPath = await _postProcessor
                .ProcessAsync(current, downloadResult, postOptions, jobCts.Token)
                .ConfigureAwait(false);

            DateTimeOffset completedUtc = DateTimeOffset.UtcNow;
            DownloadJob completedJob;
            lock (_stateLock)
            {
                if (_jobs.TryGetValue(current.Id, out DownloadJob? latest))
                {
                    current = latest;
                }

                completedJob = current with
                {
                    OutputPath = outputPath,
                    Status = DownloadJobStatus.Completed,
                    ErrorMessage = null,
                    UpdatedAtUtc = completedUtc,
                    CompletedAtUtc = completedUtc
                };

                _jobs[completedJob.Id] = completedJob;
                _liveSpeeds[completedJob.Id] = 0.0;
            }

            await PersistJobOrderedAsync(completedJob).ConfigureAwait(false);
            RaiseJobUpdated(completedJob, 0.0);
            RaiseJobsChanged();
            JobCompleted?.Invoke(this, completedJob);
        }
        catch (OperationCanceledException)
        {
            bool wasCancel;
            DownloadJob? pausedJob = null;

            lock (_stateLock)
            {
                wasCancel = _cancelRequested.Contains(current.Id);
                if (!wasCancel && _jobs.TryGetValue(current.Id, out DownloadJob? latest))
                {
                    pausedJob = latest with
                    {
                        Status = DownloadJobStatus.Paused,
                        UpdatedAtUtc = DateTimeOffset.UtcNow
                    };
                    _jobs[current.Id] = pausedJob;
                    _liveSpeeds[current.Id] = 0.0;
                }
            }

            if (pausedJob is not null)
            {
                try
                {
                    await PersistJobOrderedAsync(pausedJob).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore SQLite errors during abrupt shutdown.
                }

                RaiseJobUpdated(pausedJob, 0.0);
                RaiseJobsChanged();
            }
        }
        catch (Exception ex)
        {
            DownloadJob? failedJob = null;
            lock (_stateLock)
            {
                if (!_cancelRequested.Contains(current.Id) && _jobs.TryGetValue(current.Id, out DownloadJob? latest))
                {
                    failedJob = latest with
                    {
                        Status = DownloadJobStatus.Failed,
                        ErrorMessage = SanitizeErrorMessage(ex.Message),
                        UpdatedAtUtc = DateTimeOffset.UtcNow
                    };
                    _jobs[current.Id] = failedJob;
                    _liveSpeeds[current.Id] = 0.0;
                }
            }

            if (failedJob is not null)
            {
                try
                {
                    await PersistJobOrderedAsync(failedJob).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore secondary persistence error.
                }

                RaiseJobUpdated(failedJob, 0.0);
                RaiseJobsChanged();
                JobFailed?.Invoke(this, failedJob);
            }
        }
        finally
        {
            lock (_stateLock)
            {
                _activeJobCts.Remove(current.Id);
                _activeJobTasks.Remove(current.Id);
                _pauseRequested.Remove(current.Id);

                if (_activeDomainCounts.TryGetValue(domainKey, out int count))
                {
                    if (count <= 1)
                    {
                        _activeDomainCounts.Remove(domainKey);
                    }
                    else
                    {
                        _activeDomainCounts[domainKey] = count - 1;
                    }
                }
            }

            jobCts.Dispose();
            SignalScheduler();
        }
    }

    private void HandleMetadataResolved(Guid jobId, DownloadMetadataUpdate update)
    {
        DownloadJob? updated = null;
        double speed = 0.0;

        lock (_stateLock)
        {
            if (!_jobs.TryGetValue(jobId, out DownloadJob? existing) || _cancelRequested.Contains(jobId))
            {
                return;
            }

            updated = existing with
            {
                Title = !string.IsNullOrWhiteSpace(update.Title) ? update.Title : existing.Title,
                Artist = !string.IsNullOrWhiteSpace(update.Artist) ? update.Artist : existing.Artist,
                Tags = update.Tags is { Count: > 0 } ? update.Tags : existing.Tags,
                TotalPages = update.TotalPages is > 0 ? update.TotalPages.Value : existing.TotalPages,
                ExternalItemId = !string.IsNullOrWhiteSpace(update.ExternalItemId) ? update.ExternalItemId : existing.ExternalItemId,
                ChapterLabel = !string.IsNullOrWhiteSpace(update.ChapterLabel) ? update.ChapterLabel : existing.ChapterLabel,
                SiteName = !string.IsNullOrWhiteSpace(update.SiteName) ? update.SiteName : existing.SiteName,
                Summary = !string.IsNullOrWhiteSpace(update.Summary) ? update.Summary : existing.Summary,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };
            _jobs[jobId] = updated;
            _liveSpeeds.TryGetValue(jobId, out speed);
        }

        if (updated is not null)
        {
            _ = PersistJobBestEffortAsync(updated.Id, updated.Status);
            RaiseJobUpdated(updated, speed);
        }
    }

    private void HandleThumbnailAvailable(Guid jobId, string thumbnailPath)
    {
        DownloadJob? updated = null;
        double speed = 0.0;

        lock (_stateLock)
        {
            if (!_jobs.TryGetValue(jobId, out DownloadJob? existing) || _cancelRequested.Contains(jobId))
            {
                return;
            }

            updated = existing with
            {
                ThumbnailPath = thumbnailPath,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };
            _jobs[jobId] = updated;
            _liveSpeeds.TryGetValue(jobId, out speed);
        }

        if (updated is not null)
        {
            _ = PersistJobBestEffortAsync(updated.Id, updated.Status);
            RaiseJobUpdated(updated, speed);
        }
    }

    private void HandleProgressUpdate(Guid jobId, DownloadProgressUpdate progress)
    {
        DownloadJob? updated = null;
        bool shouldPersist = false;

        lock (_stateLock)
        {
            if (!_jobs.TryGetValue(jobId, out DownloadJob? existing) ||
                _cancelRequested.Contains(jobId) ||
                existing.Status != DownloadJobStatus.Downloading)
            {
                return;
            }

            int completedPages = Math.Max(0, progress.CompletedPages);
            int totalPages = progress.TotalPages > 0 ? Math.Max(existing.TotalPages, progress.TotalPages) : existing.TotalPages;
            long bytes = Math.Max(existing.DownloadedBytes, progress.DownloadedBytes);
            bool pageCountChanged = completedPages != existing.CompletedPages || totalPages != existing.TotalPages;

            updated = existing with
            {
                CompletedPages = completedPages,
                TotalPages = totalPages,
                DownloadedBytes = bytes,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };
            _jobs[jobId] = updated;
            _liveSpeeds[jobId] = Math.Max(0.0, progress.BytesPerSecond);

            DateTimeOffset now = DateTimeOffset.UtcNow;
            DateTimeOffset lastPersist = _lastProgressPersistUtc.GetOrAdd(jobId, DateTimeOffset.MinValue);
            if (pageCountChanged || now - lastPersist >= ProgressPersistInterval)
            {
                _lastProgressPersistUtc[jobId] = now;
                shouldPersist = true;
            }
        }

        if (updated is not null)
        {
            if (shouldPersist)
            {
                _ = PersistJobBestEffortAsync(updated.Id, DownloadJobStatus.Downloading);
            }

            RaiseJobUpdated(updated, Math.Max(0.0, progress.BytesPerSecond));
        }
    }

    private async Task PersistJobOrderedAsync(DownloadJob job)
    {
        await _persistGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await _repository.UpdateJobAsync(job, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _persistGate.Release();
        }
    }

    private async Task PersistJobBestEffortAsync(Guid jobId, DownloadJobStatus expectedStatus)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            await _persistGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            DownloadJob? snapshot = null;
            lock (_stateLock)
            {
                if (!_cancelRequested.Contains(jobId) &&
                    _jobs.TryGetValue(jobId, out DownloadJob? latest) &&
                    latest.Status == expectedStatus)
                {
                    snapshot = latest;
                }
            }

            if (snapshot is not null)
            {
                await _repository.UpdateJobAsync(snapshot, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore transient DB write failures during mid-download progress ticks.
        }
        finally
        {
            try
            {
                _persistGate.Release();
            }
            catch (ObjectDisposedException)
            {
                // Shutdown race; ignore.
            }
        }
    }

    private void SignalScheduler()
    {
        if (_disposed || _isShuttingDown)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _wakePending, 1, 0) == 0)
        {
            try
            {
                _schedulerWakeSignal.Release();
            }
            catch (SemaphoreFullException)
            {
                // Already signaled.
            }
            catch (ObjectDisposedException)
            {
                // Shutting down.
            }
        }
    }

    private void RaiseJobUpdated(DownloadJob job, double bytesPerSecond) =>
        JobUpdated?.Invoke(this, new DownloadJobUpdateEventArgs(job, bytesPerSecond));

    private void RaiseJobsChanged() =>
        JobsChanged?.Invoke(this, EventArgs.Empty);

    private static int GetStatusPriority(DownloadJobStatus status) => status switch
    {
        DownloadJobStatus.Downloading => 5,
        DownloadJobStatus.Packaging => 4,
        DownloadJobStatus.Queued => 3,
        DownloadJobStatus.Paused => 2,
        DownloadJobStatus.Completed => 1,
        _ => 0
    };

    private static string SanitizeErrorMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "Download failed.";
        }

        string singleLine = message.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return singleLine.Length > 220 ? singleLine[..220] + "..." : singleLine;
    }

    private static void TryDeleteDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Ignore best-effort cleanup failure.
        }
    }

    private static void TryDeleteCompletedOutput(string outputPath)
    {
        try
        {
            if (File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }
            else if (Directory.Exists(outputPath))
            {
                Directory.Delete(outputPath, recursive: true);
            }
        }
        catch
        {
            // Ignore delete errors if output was already moved or locked externally.
        }
    }
}
