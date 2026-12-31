using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Downloads;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Infrastructure.Downloads;

namespace Miharu.Desktop.Services;

/// <summary>
/// Lightweight, Native AOT-safe in-app toast notification service for download completion
/// and failure feedback with batch coalescing, hover-paused auto-dismiss, and testable scheduling.
/// </summary>
public sealed partial class AppToastService : ObservableObject, IDisposable
{
    public static readonly TimeSpan DefaultAutoDismissDelay = TimeSpan.FromMilliseconds(4000);
    public static readonly TimeSpan DefaultHoverResumeDelay = TimeSpan.FromMilliseconds(2000);

    private readonly DownloadQueueService? _queueService;
    private readonly Action<Action> _dispatchToUi;
    private readonly TimeSpan _autoDismissDelay;
    private readonly TimeSpan _hoverResumeDelay;
    private readonly Action<string> _openFolderAction;
    private Action? _navigateToDownloader;

    private CancellationTokenSource? _dismissCts;
    private int _dismissGeneration;
    private bool _isPointerHovered;
    private int _coalescedCount;
    private bool _isFailureBatch;
    private string? _singleOutputPath;
    private bool _disposed;

    [ObservableProperty]
    private bool _isVisible;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _message = string.Empty;

    [ObservableProperty]
    private string _actionLabel = string.Empty;

    [ObservableProperty]
    private bool _hasAction;

    [ObservableProperty]
    private MiharuIconKind _iconKind = MiharuIconKind.CheckCircle;

    [ObservableProperty]
    private bool _isError;

    public AppToastService(
        DownloadQueueService? queueService = null,
        Action<Action>? dispatchToUi = null,
        TimeSpan? autoDismissDelay = null,
        TimeSpan? hoverResumeDelay = null,
        Action<string>? openFolderAction = null)
    {
        _queueService = queueService;
        _dispatchToUi = dispatchToUi ?? (static action => Dispatcher.UIThread.Post(action));
        _autoDismissDelay = autoDismissDelay ?? DefaultAutoDismissDelay;
        _hoverResumeDelay = hoverResumeDelay ?? DefaultHoverResumeDelay;
        _openFolderAction = openFolderAction ?? (static path => _ = TryOpenInExplorer(path));

        if (_queueService is not null)
        {
            _queueService.JobCompleted += OnJobCompleted;
            _queueService.JobFailed += OnJobFailed;
        }
    }

    public int CoalescedCount => _coalescedCount;

    public void AttachNavigateToDownloader(Action navigateToDownloader)
    {
        ArgumentNullException.ThrowIfNull(navigateToDownloader);
        _navigateToDownloader = navigateToDownloader;
    }

    /// <summary>
    /// Handles a completed download job, coalescing rapid consecutive completions into a single toast.
    /// </summary>
    public void NotifyJobCompleted(DownloadJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        _dispatchToUi(() => ShowCompletionOnUi(job));
    }

    /// <summary>
    /// Handles a failed download job, resetting any prior completion state so stale folder actions never leak.
    /// </summary>
    public void NotifyJobFailed(DownloadJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        _dispatchToUi(() => ShowFailureOnUi(job));
    }

    /// <summary>
    /// Pauses auto-dismiss while hovered and schedules a shorter resume countdown when the pointer leaves.
    /// </summary>
    public void SetPointerHovered(bool isHovered)
    {
        if (_disposed)
        {
            return;
        }

        _isPointerHovered = isHovered;
        if (!IsVisible)
        {
            return;
        }

        if (isHovered)
        {
            CancelDismissTimer();
        }
        else
        {
            ScheduleDismiss(_hoverResumeDelay);
        }
    }

    [RelayCommand]
    public void InvokeAction()
    {
        if (_disposed || !IsVisible)
        {
            return;
        }

        bool isSingleCompletion = !_isFailureBatch && _coalescedCount == 1 && !string.IsNullOrWhiteSpace(_singleOutputPath);
        string? outputPath = _singleOutputPath;
        Dismiss();

        if (isSingleCompletion && outputPath is not null)
        {
            _openFolderAction(outputPath);
            return;
        }

        _navigateToDownloader?.Invoke();
    }

    [RelayCommand]
    public void Dismiss()
    {
        CancelDismissTimer();
        _isPointerHovered = false;
        _coalescedCount = 0;
        _isFailureBatch = false;
        _singleOutputPath = null;
        IsVisible = false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelDismissTimer();

        if (_queueService is not null)
        {
            _queueService.JobCompleted -= OnJobCompleted;
            _queueService.JobFailed -= OnJobFailed;
        }
    }

    /// <summary>
    /// Safely opens a downloaded file (selected in Explorer) or directory, falling back to its parent directory if moved.
    /// </summary>
    public static bool TryOpenInExplorer(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return false;
        }

        try
        {
            string fullPath = Path.GetFullPath(rawPath);

            if (File.Exists(fullPath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{fullPath}\"",
                    UseShellExecute = false
                });
                return true;
            }

            if (Directory.Exists(fullPath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{fullPath}\"",
                    UseShellExecute = false
                });
                return true;
            }

            string? parentDir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrWhiteSpace(parentDir) && Directory.Exists(parentDir))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{parentDir}\"",
                    UseShellExecute = false
                });
                return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("AppToastService.TryOpenInExplorer", ex, $"Path={rawPath}");
            return false;
        }
    }

    private void OnJobCompleted(object? sender, DownloadJob job) => NotifyJobCompleted(job);

    private void OnJobFailed(object? sender, DownloadJob job) => NotifyJobFailed(job);

    private void ShowCompletionOnUi(DownloadJob job)
    {
        if (_disposed)
        {
            return;
        }

        // Reset cleanly if switching categories (e.g., failure toast was visible) or starting fresh.
        if (!IsVisible || _isFailureBatch)
        {
            _isFailureBatch = false;
            _coalescedCount = 0;
            _singleOutputPath = null;
        }

        _coalescedCount++;
        IsError = false;
        IconKind = MiharuIconKind.CheckCircle;

        if (_coalescedCount == 1)
        {
            _singleOutputPath = job.OutputPath;
            Title = "Download Complete";
            Message = string.IsNullOrWhiteSpace(job.Title) ? "Downloaded 1 item" : job.Title;

            bool canOpen = !string.IsNullOrWhiteSpace(job.OutputPath);
            ActionLabel = canOpen ? "Open Folder" : "View Queue";
            HasAction = canOpen || _navigateToDownloader is not null;
        }
        else
        {
            _singleOutputPath = null;
            Title = "Downloads Complete";
            Message = string.Create(CultureInfo.InvariantCulture, $"Downloaded {_coalescedCount} items");
            ActionLabel = "View Queue";
            HasAction = _navigateToDownloader is not null;
        }

        IsVisible = true;
        if (!_isPointerHovered)
        {
            ScheduleDismiss(_autoDismissDelay);
        }
    }

    private void ShowFailureOnUi(DownloadJob job)
    {
        if (_disposed)
        {
            return;
        }

        // Reset cleanly if switching from completion toast so a stale OutputPath is never retained.
        if (!IsVisible || !_isFailureBatch)
        {
            _isFailureBatch = true;
            _coalescedCount = 0;
            _singleOutputPath = null;
        }

        _coalescedCount++;
        IsError = true;
        IconKind = MiharuIconKind.WarningCircle;

        if (_coalescedCount == 1)
        {
            Title = "Download Failed";
            Message = string.IsNullOrWhiteSpace(job.Title) ? "A download failed" : job.Title;
        }
        else
        {
            Title = "Downloads Failed";
            Message = string.Create(CultureInfo.InvariantCulture, $"{_coalescedCount} downloads failed");
        }

        ActionLabel = "View Queue";
        HasAction = _navigateToDownloader is not null;
        IsVisible = true;

        if (!_isPointerHovered)
        {
            ScheduleDismiss(_autoDismissDelay);
        }
    }

    private void ScheduleDismiss(TimeSpan delay)
    {
        CancelDismissTimer();
        if (_disposed || delay <= TimeSpan.Zero)
        {
            return;
        }

        int generation = _dismissGeneration;
        var cts = new CancellationTokenSource();
        _dismissCts = cts;
        CancellationToken token = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
                _dispatchToUi(() =>
                {
                    if (_disposed || token.IsCancellationRequested || generation != _dismissGeneration || _isPointerHovered)
                    {
                        return;
                    }

                    Dismiss();
                });
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer toast, hover pause, dismiss, or disposal.
            }
        }, CancellationToken.None);
    }

    private void CancelDismissTimer()
    {
        _dismissGeneration++;
        CancellationTokenSource? cts = _dismissCts;
        _dismissCts = null;
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed.
            }

            cts.Dispose();
        }
    }
}
