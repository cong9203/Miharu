using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Downloads;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Presentation ViewModel for a single download job card inside <see cref="DownloaderViewModel"/>.
/// Loads cached WebP thumbnails via in-memory byte copy so deleting/removing jobs never hits Windows file locks.
/// </summary>
public sealed partial class DownloadJobItemViewModel : ObservableObject, IDisposable
{
    private readonly Func<DownloadJobItemViewModel, Task> _pauseAction;
    private readonly Func<DownloadJobItemViewModel, Task> _resumeAction;
    private readonly Func<DownloadJobItemViewModel, Task> _retryAction;
    private readonly Func<DownloadJobItemViewModel, Task> _moveToTopAction;
    private readonly Action<DownloadJobItemViewModel> _openFolderAction;
    private readonly Action<DownloadJobItemViewModel> _requestCancelOrRemoveAction;

    private string? _loadedThumbnailPath;
    private int _thumbnailLoadVersion;
    private bool _disposed;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string? _artist;

    [ObservableProperty]
    private DownloadJobStatus _status;

    [ObservableProperty]
    private int _totalPages;

    [ObservableProperty]
    private int _completedPages;

    [ObservableProperty]
    private long _downloadedBytes;

    [ObservableProperty]
    private double _bytesPerSecond;

    [ObservableProperty]
    private string? _outputPath;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private int _queuePriority;

    [ObservableProperty]
    private Bitmap? _thumbnailBitmap;

    public DownloadJobItemViewModel(
        DownloadJob job,
        double initialSpeedBytesPerSecond,
        Func<DownloadJobItemViewModel, Task> pauseAction,
        Func<DownloadJobItemViewModel, Task> resumeAction,
        Func<DownloadJobItemViewModel, Task> retryAction,
        Func<DownloadJobItemViewModel, Task> moveToTopAction,
        Action<DownloadJobItemViewModel> openFolderAction,
        Action<DownloadJobItemViewModel> requestCancelOrRemoveAction)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(pauseAction);
        ArgumentNullException.ThrowIfNull(resumeAction);
        ArgumentNullException.ThrowIfNull(retryAction);
        ArgumentNullException.ThrowIfNull(moveToTopAction);
        ArgumentNullException.ThrowIfNull(openFolderAction);
        ArgumentNullException.ThrowIfNull(requestCancelOrRemoveAction);

        JobId = job.Id;
        SourceKind = job.SourceKind;
        SourceUrl = job.SourceUrl;
        CreatedAtUtc = job.CreatedAtUtc;
        SourceBadgeText = DownloadUrlClassifier.GetSourceDisplayLabel(job.SourceKind);

        _pauseAction = pauseAction;
        _resumeAction = resumeAction;
        _retryAction = retryAction;
        _moveToTopAction = moveToTopAction;
        _openFolderAction = openFolderAction;
        _requestCancelOrRemoveAction = requestCancelOrRemoveAction;

        ApplyUpdate(job, initialSpeedBytesPerSecond);
    }

    public Guid JobId { get; }
    public DownloadSourceKind SourceKind { get; }
    public string SourceUrl { get; }
    public DateTimeOffset CreatedAtUtc { get; }
    public string SourceBadgeText { get; }

    public bool HasThumbnail => ThumbnailBitmap is not null;

    public string StatusBadgeText => Status switch
    {
        DownloadJobStatus.Queued => "Queued",
        DownloadJobStatus.Downloading => "Downloading",
        DownloadJobStatus.Paused => "Paused",
        DownloadJobStatus.Packaging => "Packaging",
        DownloadJobStatus.Completed => "Completed",
        DownloadJobStatus.Failed => "Failed",
        _ => "Queued"
    };

    public bool IsQueued => Status == DownloadJobStatus.Queued;
    public bool IsDownloading => Status == DownloadJobStatus.Downloading;
    public bool IsPaused => Status == DownloadJobStatus.Paused;
    public bool IsPackaging => Status == DownloadJobStatus.Packaging;
    public bool IsCompleted => Status == DownloadJobStatus.Completed;
    public bool IsFailed => Status == DownloadJobStatus.Failed;
    public bool IsActiveState => Status is DownloadJobStatus.Queued or DownloadJobStatus.Downloading or DownloadJobStatus.Packaging;

    public bool CanPause => Status is DownloadJobStatus.Queued or DownloadJobStatus.Downloading;
    public bool CanResume => Status == DownloadJobStatus.Paused;
    public bool CanRetry => Status == DownloadJobStatus.Failed;
    public bool CanMoveToTop => Status is DownloadJobStatus.Queued or DownloadJobStatus.Paused;
    public bool CanOpenFolder => Status == DownloadJobStatus.Completed && !string.IsNullOrWhiteSpace(OutputPath);

    public bool HasError => Status == DownloadJobStatus.Failed && !string.IsNullOrWhiteSpace(ErrorMessage);

    public double ProgressPercent => DownloadTelemetryFormatter.CalculateProgressPercent(CompletedPages, TotalPages, Status);

    public bool IsProgressIndeterminate =>
        (Status == DownloadJobStatus.Downloading && TotalPages <= 0) ||
        Status == DownloadJobStatus.Packaging;

    public string TelemetryLine => DownloadTelemetryFormatter.FormatTelemetryLine(
        Status,
        CompletedPages,
        TotalPages,
        DownloadedBytes,
        BytesPerSecond);

    public string CancelRemoveTooltip => Status == DownloadJobStatus.Completed
        ? "Remove from list"
        : "Cancel download";

    public void ApplyUpdate(DownloadJob job, double bytesPerSecond)
    {
        if (_disposed)
        {
            return;
        }

        Title = job.Title;
        Artist = job.Artist;
        Status = job.Status;
        TotalPages = job.TotalPages;
        CompletedPages = job.CompletedPages;
        DownloadedBytes = job.DownloadedBytes;
        BytesPerSecond = job.Status == DownloadJobStatus.Downloading ? Math.Max(0.0, bytesPerSecond) : 0.0;
        OutputPath = job.OutputPath;
        ErrorMessage = job.ErrorMessage;
        QueuePriority = job.QueuePriority;

        NotifyComputedProperties();

        if (!string.IsNullOrWhiteSpace(job.ThumbnailPath) &&
            !string.Equals(_loadedThumbnailPath, job.ThumbnailPath, StringComparison.OrdinalIgnoreCase))
        {
            BeginLoadThumbnail(job.ThumbnailPath);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Interlocked.Increment(ref _thumbnailLoadVersion);
        Bitmap? existing = ThumbnailBitmap;
        ThumbnailBitmap = null;
        existing?.Dispose();
    }

    partial void OnThumbnailBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasThumbnail));

    [RelayCommand]
    private Task PauseAsync() => _pauseAction(this);

    [RelayCommand]
    private Task ResumeAsync() => _resumeAction(this);

    [RelayCommand]
    private Task RetryAsync() => _retryAction(this);

    [RelayCommand]
    private Task MoveToTopAsync() => _moveToTopAction(this);

    [RelayCommand]
    private void OpenFolder() => _openFolderAction(this);

    [RelayCommand]
    private void RequestCancelOrRemove() => _requestCancelOrRemoveAction(this);

    private void NotifyComputedProperties()
    {
        OnPropertyChanged(nameof(StatusBadgeText));
        OnPropertyChanged(nameof(IsQueued));
        OnPropertyChanged(nameof(IsDownloading));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(IsPackaging));
        OnPropertyChanged(nameof(IsCompleted));
        OnPropertyChanged(nameof(IsFailed));
        OnPropertyChanged(nameof(IsActiveState));
        OnPropertyChanged(nameof(CanPause));
        OnPropertyChanged(nameof(CanResume));
        OnPropertyChanged(nameof(CanRetry));
        OnPropertyChanged(nameof(CanMoveToTop));
        OnPropertyChanged(nameof(CanOpenFolder));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ProgressPercent));
        OnPropertyChanged(nameof(IsProgressIndeterminate));
        OnPropertyChanged(nameof(TelemetryLine));
        OnPropertyChanged(nameof(CancelRemoveTooltip));
    }

    private void BeginLoadThumbnail(string thumbnailPath)
    {
        _loadedThumbnailPath = thumbnailPath;
        int version = Interlocked.Increment(ref _thumbnailLoadVersion);

        _ = Task.Run(async () =>
        {
            try
            {
                if (!File.Exists(thumbnailPath))
                {
                    return;
                }

                // Read into an in-memory buffer so Avalonia never holds an open OS file lock on the thumbnail file.
                byte[] bytes = await File.ReadAllBytesAsync(thumbnailPath).ConfigureAwait(false);
                if (bytes.Length == 0 || _disposed || Volatile.Read(ref _thumbnailLoadVersion) != version)
                {
                    return;
                }

                using var ms = new MemoryStream(bytes, writable: false);
                var bitmap = new Bitmap(ms);

                Dispatcher.UIThread.Post(() =>
                {
                    if (_disposed || Volatile.Read(ref _thumbnailLoadVersion) != version)
                    {
                        bitmap.Dispose();
                        return;
                    }

                    Bitmap? old = ThumbnailBitmap;
                    ThumbnailBitmap = bitmap;
                    old?.Dispose();
                });
            }
            catch
            {
                // Ignore transient thumbnail decode failures.
            }
        });
    }
}
