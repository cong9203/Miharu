using System.Collections.Concurrent;
using System.Globalization;
using Miharu.Core.Downloads;
using Miharu.Infrastructure.IO;

namespace Miharu.Infrastructure.Downloads;

/// <summary>
/// Event payload emitted whenever a download job's state, metadata, or live speed changes.
/// </summary>
public sealed record DownloadJobUpdateEventArgs(DownloadJob Job, double BytesPerSecond);

/// <summary>
/// Coordinates persistent download jobs across hybrid providers (native C# Pixiv,
/// <c>gallery-dl.exe</c> for Hitomi.la/generic sites, and MangaDex)
/// with live dynamic global concurrency (<c>1–8</c>), polite per-domain caps (<c>2</c> max/host),
/// crash recovery (<c>Downloading/Packaging -&gt; Paused</c>), and deterministic cleanup.
/// </summary>
public sealed partial class DownloadQueueService : IDisposable
{
    public const int MaxPerDomainConcurrency = 2;
    private static readonly TimeSpan ProgressPersistInterval = TimeSpan.FromSeconds(2);

    private readonly IDownloadQueueRepository _repository;
    private readonly IReadOnlyList<IDownloadSourceHandler> _handlers;
    private readonly IDownloadPostProcessor _postProcessor;
    private readonly Func<DownloadRuntimeSettings> _getSettings;
    private readonly string _stagingRootDirectory;

    // Lock ordering invariant: always acquire _persistGate before _stateLock (never hold _stateLock across await).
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
            return FindActiveJobByUrlUnlocked(canonicalUrl);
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
    /// Serializes deduplication and registration under <c>_persistGate</c> (<c>_persistGate -&gt; _stateLock</c>)
    /// so concurrent enqueues for the same canonical URL deterministically resolve to a single active job.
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
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            await _persistGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            throw new ObjectDisposedException(nameof(DownloadQueueService));
        }

        DownloadJob insertedJob;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            lock (_stateLock)
            {
                DownloadJob? existing = FindActiveJobByUrlUnlocked(classified.CanonicalUrl);
                if (existing is not null)
                {
                    return (existing, true);
                }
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

            insertedJob = job;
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

        RaiseJobUpdated(insertedJob, 0.0);
        RaiseJobsChanged();
        SignalScheduler();

        return (insertedJob, false);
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
            FileSystemCleanup.TryDeleteDirectory(job.WorkingDirectory);
        }
        else if (deleteCompletedOutputFiles && !string.IsNullOrWhiteSpace(job.OutputPath))
        {
            FileSystemCleanup.TryDeleteFileOrDirectory(job.OutputPath);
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

    private DownloadJob? FindActiveJobByUrlUnlocked(string canonicalUrl)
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
}
