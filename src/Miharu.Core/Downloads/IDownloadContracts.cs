namespace Miharu.Core.Downloads;

/// <summary>
/// Direct SQLite persistence repository for download queue jobs (<c>v007_DownloaderQueue</c>).
/// </summary>
public interface IDownloadQueueRepository
{
    Task<IReadOnlyList<DownloadJob>> GetAllJobsAsync(CancellationToken cancellationToken = default);

    Task<DownloadJob?> GetJobByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task InsertJobAsync(DownloadJob job, CancellationToken cancellationToken = default);

    Task UpdateJobAsync(DownloadJob job, CancellationToken cancellationToken = default);

    Task UpdateJobPriorityAsync(
        Guid id,
        int queuePriority,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Transitions any interrupted <see cref="DownloadJobStatus.Downloading"/> or
    /// <see cref="DownloadJobStatus.Packaging"/> jobs to <see cref="DownloadJobStatus.Paused"/>
    /// on application startup so no job is left stuck after an unexpected shutdown.
    /// </summary>
    Task<int> TransitionInterruptedJobsToPausedAsync(CancellationToken cancellationToken = default);

    Task DeleteJobAsync(Guid id, CancellationToken cancellationToken = default);

    Task<int> DeleteCompletedJobsAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Provider abstraction for downloading pages into a staging directory (Pixiv, MangaDex, Hitomi, gallery-dl).
/// </summary>
public interface IDownloadSourceHandler
{
    DownloadSourceKind SourceKind { get; }

    bool CanHandle(DownloadSourceKind sourceKind);

    Task<DownloadSourceExecutionResult> DownloadToStagingAsync(
        DownloadJob job,
        string stagingDirectory,
        DownloadExecutionCallbacks callbacks,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Unified zero-reflection C# post-processor handling deterministic file naming,
/// optional <c>ComicInfo.xml</c>, subfolder template resolution, and Store-mode ZIP/CBZ packaging.
/// </summary>
public interface IDownloadPostProcessor
{
    Task<string> ProcessAsync(
        DownloadJob job,
        DownloadSourceExecutionResult executionResult,
        DownloadPostProcessOptions options,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Manages the on-demand <c>gallery-dl.exe</c> sidecar binary under <c>%LocalAppData%\Miharu\tools\gallery-dl.exe</c>.
/// </summary>
public interface IGalleryDlToolManager
{
    string ExecutablePath { get; }

    bool IsInstalled { get; }

    /// <summary>
    /// Synchronously inspects disk presence and any cached local version without spawning
    /// <c>gallery-dl.exe --version</c>, preventing false "Not installed" flashes on UI open.
    /// </summary>
    GalleryDlToolStatus GetQuickInstalledStatus();

    Task<GalleryDlToolStatus> GetInstalledStatusAsync(CancellationToken cancellationToken = default);

    Task<GalleryDlToolStatus> CheckLatestReleaseAsync(CancellationToken cancellationToken = default);

    Task<GalleryDlToolStatus> DownloadOrUpdateAsync(
        IProgress<double>? progress = null,
        Func<bool>? hasActiveGalleryDlJobs = null,
        CancellationToken cancellationToken = default);
}
