namespace Miharu.Core.Downloads;

/// <summary>
/// Supported download source providers (designed so Brief #20 MangaDex plugs in without queue refactoring).
/// </summary>
public enum DownloadSourceKind
{
    Pixiv = 0,
    MangaDex = 1,
    Hitomi = 2,
    GalleryDl = 3
}

/// <summary>
/// Persisted lifecycle status for a download job in <c>DownloadJobs</c>.
/// </summary>
public enum DownloadJobStatus
{
    Queued = 0,
    Downloading = 1,
    Paused = 2,
    Packaging = 3,
    Completed = 4,
    Failed = 5
}

/// <summary>
/// Deterministic page file naming format applied by the unified post-processor.
/// </summary>
public enum DownloadFileNamingFormat
{
    Original = 0,
    Number = 1,
    NumberPlusOriginal = 2
}

/// <summary>
/// Output packaging mode configured per download source.
/// </summary>
public enum DownloadOutputFormat
{
    NoCompression = 0,
    Zip = 1,
    Cbz = 2
}

/// <summary>
/// Per-source output format and subfolder template rule.
/// </summary>
public sealed record DownloadSourceRule(
    DownloadOutputFormat OutputFormat,
    string SubfolderPattern);

/// <summary>
/// Post-processing options resolved from application settings for a specific download job.
/// </summary>
public sealed record DownloadPostProcessOptions(
    string BaseDownloadDirectory,
    DownloadFileNamingFormat FileNamingFormat,
    bool GenerateComicInfoXml,
    DownloadOutputFormat OutputFormat,
    string SubfolderPattern);

/// <summary>
/// Snapshot of live runtime downloader settings consumed by the queue engine.
/// </summary>
public sealed record DownloadRuntimeSettings(
    string BaseDownloadDirectory,
    DownloadFileNamingFormat FileNamingFormat,
    bool GenerateComicInfoXml,
    int MaxConcurrentDownloads,
    DownloadSourceRule PixivRule,
    DownloadSourceRule MangaDexRule,
    DownloadSourceRule HitomiRule,
    DownloadSourceRule OtherRule)
{
    public DownloadSourceRule GetRuleFor(DownloadSourceKind sourceKind) => sourceKind switch
    {
        DownloadSourceKind.Pixiv => PixivRule,
        DownloadSourceKind.MangaDex => MangaDexRule,
        DownloadSourceKind.Hitomi => HitomiRule,
        _ => OtherRule
    };

    public DownloadPostProcessOptions ToPostProcessOptions(DownloadSourceKind sourceKind)
    {
        DownloadSourceRule rule = GetRuleFor(sourceKind);
        return new DownloadPostProcessOptions(
            BaseDownloadDirectory: BaseDownloadDirectory,
            FileNamingFormat: FileNamingFormat,
            GenerateComicInfoXml: GenerateComicInfoXml,
            OutputFormat: rule.OutputFormat,
            SubfolderPattern: rule.SubfolderPattern);
    }
}

/// <summary>
/// Persisted download queue job stored in SQLite table <c>DownloadJobs</c> (<c>v007_DownloaderQueue</c>).
/// </summary>
public sealed record DownloadJob(
    Guid Id,
    DownloadSourceKind SourceKind,
    string SourceUrl,
    string Title,
    string? Artist,
    IReadOnlyList<string> Tags,
    string? ThumbnailPath,
    string WorkingDirectory,
    string? OutputPath,
    DownloadJobStatus Status,
    int TotalPages,
    int CompletedPages,
    long DownloadedBytes,
    string? ErrorMessage,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    string? ExternalItemId = null,
    string? ChapterLabel = null,
    string? SiteName = null,
    string? Summary = null,
    int QueuePriority = 0)
{
    public bool IsActive => Status is DownloadJobStatus.Queued or DownloadJobStatus.Downloading or DownloadJobStatus.Packaging;
}

/// <summary>
/// A single staged image file downloaded by a source handler prior to post-processing.
/// </summary>
public sealed record DownloadStagedFile(
    string StagedFilePath,
    string OriginalFileName);

/// <summary>
/// Output produced by an <see cref="IDownloadSourceHandler"/> before unified post-processing runs.
/// </summary>
public sealed record DownloadSourceExecutionResult(
    IReadOnlyList<DownloadStagedFile> StagedFiles,
    string Title,
    string? Artist,
    IReadOnlyList<string> Tags,
    string? ExternalItemId = null,
    string? ChapterLabel = null,
    string? SiteName = null,
    string? Summary = null);

/// <summary>
/// Incremental metadata resolved during source probing or API lookup.
/// </summary>
public sealed record DownloadMetadataUpdate(
    string? Title,
    string? Artist,
    IReadOnlyList<string>? Tags,
    int? TotalPages,
    string? ExternalItemId = null,
    string? ChapterLabel = null,
    string? SiteName = null,
    string? Summary = null);

/// <summary>
/// Incremental progress telemetry reported by a running download handler.
/// </summary>
public sealed record DownloadProgressUpdate(
    int CompletedPages,
    int TotalPages,
    long DownloadedBytes,
    double BytesPerSecond);

/// <summary>
/// Callback bundle supplied by the queue orchestrator to an <see cref="IDownloadSourceHandler"/>.
/// </summary>
public sealed record DownloadExecutionCallbacks(
    Action<DownloadMetadataUpdate> OnMetadataResolved,
    Action<string> OnThumbnailAvailable,
    Action<DownloadProgressUpdate> OnProgress);

/// <summary>
/// Installation and update state for the on-demand <c>gallery-dl.exe</c> sidecar binary.
/// </summary>
public enum GalleryDlInstallState
{
    NotInstalled = 0,
    UpToDate = 1,
    UpdateAvailable = 2,
    Checking = 3
}

/// <summary>
/// Status snapshot returned by <see cref="IGalleryDlToolManager"/>.
/// </summary>
public sealed record GalleryDlToolStatus(
    GalleryDlInstallState State,
    string? InstalledVersion,
    string? LatestVersion,
    string? DownloadUrl,
    string StatusMessage);
