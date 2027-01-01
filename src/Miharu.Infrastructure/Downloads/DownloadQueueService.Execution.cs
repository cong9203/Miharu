using Miharu.Core.Downloads;

namespace Miharu.Infrastructure.Downloads;

public sealed partial class DownloadQueueService
{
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
            DownloadJob? startingSnapshot = null;
            lock (_stateLock)
            {
                if (!_cancelRequested.Contains(current.Id) &&
                    !_pauseRequested.Contains(current.Id) &&
                    _jobs.TryGetValue(current.Id, out DownloadJob? latest) &&
                    latest.Status == DownloadJobStatus.Downloading)
                {
                    startingSnapshot = latest;
                }
            }

            if (startingSnapshot is not null)
            {
                await PersistJobOrderedAsync(startingSnapshot, DownloadJobStatus.Downloading).ConfigureAwait(false);
                RaiseJobUpdated(startingSnapshot, 0.0);
                RaiseJobsChanged();
            }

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
}
