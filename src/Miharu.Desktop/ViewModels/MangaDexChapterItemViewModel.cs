using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Row ViewModel representing a single chapter in <c>MangaDexDetailView</c>, supporting
/// inline Read, Download (with live queue status &amp; Downloaded badge), multi-select,
/// reading progress bar, Mark Read / Unread, Mark Previous as Read, and External link launch.
/// </summary>
public sealed partial class MangaDexChapterItemViewModel : ObservableObject
{
    private readonly Action<MangaDexChapter> _readAction;
    private readonly Func<MangaDexChapter, Task> _downloadAction;
    private readonly Action<string> _openExternalAction;
    private readonly Func<MangaDexChapterItemViewModel, Task> _toggleReadAction;
    private readonly Func<MangaDexChapterItemViewModel, Task> _markPreviousReadAction;
    private readonly Action _selectionChangedCallback;

    [ObservableProperty]
    private bool _isSelectedForBatch;

    [ObservableProperty]
    private DownloadJobStatus? _downloadStatus;

    [ObservableProperty]
    private int _lastPageIndex;

    [ObservableProperty]
    private int _progressTotalPages;

    [ObservableProperty]
    private bool _isCompleted;

    public MangaDexChapterItemViewModel(
        MangaDexChapter chapter,
        DownloadJobStatus? initialDownloadStatus,
        MangaDexReadingProgress? initialProgress,
        Action<MangaDexChapter> readAction,
        Func<MangaDexChapter, Task> downloadAction,
        Action<string> openExternalAction,
        Func<MangaDexChapterItemViewModel, Task> toggleReadAction,
        Func<MangaDexChapterItemViewModel, Task> markPreviousReadAction,
        Action selectionChangedCallback)
    {
        ArgumentNullException.ThrowIfNull(chapter);
        ArgumentNullException.ThrowIfNull(readAction);
        ArgumentNullException.ThrowIfNull(downloadAction);
        ArgumentNullException.ThrowIfNull(openExternalAction);
        ArgumentNullException.ThrowIfNull(toggleReadAction);
        ArgumentNullException.ThrowIfNull(markPreviousReadAction);
        ArgumentNullException.ThrowIfNull(selectionChangedCallback);

        Chapter = chapter;
        _downloadStatus = initialDownloadStatus;
        _lastPageIndex = Math.Max(0, initialProgress?.LastPageIndex ?? 0);
        _progressTotalPages = Math.Max(chapter.PageCount, initialProgress?.TotalPages ?? 0);
        _isCompleted = initialProgress?.IsCompleted ?? false;
        _readAction = readAction;
        _downloadAction = downloadAction;
        _openExternalAction = openExternalAction;
        _toggleReadAction = toggleReadAction;
        _markPreviousReadAction = markPreviousReadAction;
        _selectionChangedCallback = selectionChangedCallback;

        DisplayTitle = chapter.DisplayTitle;
        LanguageCode = MangaDexLanguage.GetCompactCode(chapter.TranslatedLanguage);
        ScanlationGroup = string.IsNullOrWhiteSpace(chapter.ScanlationGroup) ? "No Group" : chapter.ScanlationGroup;
        PageCountLabel = chapter.IsExternalOnly
            ? "External"
            : string.Create(CultureInfo.InvariantCulture, $"{chapter.PageCount}p");
        UploadDateLabel = MangaDexUpdateItemViewModel.FormatRelativeDate(chapter.PublishAtUtc);
        MetadataLine = $"{ScanlationGroup} · {PageCountLabel} · {UploadDateLabel}";
    }

    public MangaDexChapter Chapter { get; }
    public string DisplayTitle { get; }
    public string LanguageCode { get; }
    public string ScanlationGroup { get; }
    public string PageCountLabel { get; }
    public string UploadDateLabel { get; }
    public string MetadataLine { get; }

    public bool IsExternalOnly => Chapter.IsExternalOnly;
    public bool IsReadable => !Chapter.IsExternalOnly;

    public bool IsInProgress => !IsCompleted && LastPageIndex > 0 && ProgressTotalPages > 0;
    public double ProgressFraction => IsCompleted
        ? 1.0
        : (ProgressTotalPages > 0 ? Math.Clamp((double)(LastPageIndex + 1) / ProgressTotalPages, 0.0, 1.0) : 0.0);
    public string ProgressLabel => ProgressTotalPages > 0
        ? string.Create(CultureInfo.InvariantCulture, $"{Math.Min(LastPageIndex + 1, ProgressTotalPages)} / {ProgressTotalPages}")
        : string.Empty;
    public double RowOpacity => IsCompleted ? 0.62 : 1.0;

    public string MarkReadMenuLabel => IsCompleted ? "Mark as Unread" : "Mark as Read";
    public string MarkReadTooltip => IsCompleted ? "Mark chapter as unread" : "Mark chapter as read";

    public bool IsDownloadActive => DownloadStatus is DownloadJobStatus.Queued or DownloadJobStatus.Downloading or DownloadJobStatus.Packaging;
    public bool IsDownloadCompleted => DownloadStatus == DownloadJobStatus.Completed;
    public bool IsDownloadHighlighted => IsDownloadActive || IsDownloadCompleted;

    public string DownloadButtonLabel => DownloadStatus switch
    {
        DownloadJobStatus.Downloading => "Downloading",
        DownloadJobStatus.Packaging => "Packaging",
        DownloadJobStatus.Queued => "Queued",
        DownloadJobStatus.Completed => "Downloaded",
        _ => "Download"
    };

    public string DownloadTooltip => DownloadStatus switch
    {
        DownloadJobStatus.Downloading or DownloadJobStatus.Queued or DownloadJobStatus.Packaging => "View active download in Downloader",
        DownloadJobStatus.Completed => "Downloaded (click to download again)",
        _ => "Download chapter"
    };

    public void ApplyProgress(MangaDexReadingProgress? progress)
    {
        LastPageIndex = Math.Max(0, progress?.LastPageIndex ?? 0);
        ProgressTotalPages = Math.Max(Chapter.PageCount, progress?.TotalPages ?? 0);
        IsCompleted = progress?.IsCompleted ?? false;
    }

    partial void OnIsSelectedForBatchChanged(bool value) => _selectionChangedCallback();

    partial void OnDownloadStatusChanged(DownloadJobStatus? value)
    {
        OnPropertyChanged(nameof(IsDownloadActive));
        OnPropertyChanged(nameof(IsDownloadCompleted));
        OnPropertyChanged(nameof(IsDownloadHighlighted));
        OnPropertyChanged(nameof(DownloadButtonLabel));
        OnPropertyChanged(nameof(DownloadTooltip));
    }

    partial void OnLastPageIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsInProgress));
        OnPropertyChanged(nameof(ProgressFraction));
        OnPropertyChanged(nameof(ProgressLabel));
    }

    partial void OnProgressTotalPagesChanged(int value)
    {
        OnPropertyChanged(nameof(IsInProgress));
        OnPropertyChanged(nameof(ProgressFraction));
        OnPropertyChanged(nameof(ProgressLabel));
    }

    partial void OnIsCompletedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsInProgress));
        OnPropertyChanged(nameof(ProgressFraction));
        OnPropertyChanged(nameof(RowOpacity));
        OnPropertyChanged(nameof(MarkReadMenuLabel));
        OnPropertyChanged(nameof(MarkReadTooltip));
    }

    [RelayCommand]
    private void ToggleBatchSelection()
    {
        if (IsReadable)
        {
            IsSelectedForBatch = !IsSelectedForBatch;
        }
    }

    [RelayCommand]
    private void Read()
    {
        if (IsReadable)
        {
            _readAction(Chapter);
        }
    }

    [RelayCommand]
    private Task DownloadAsync() => IsReadable ? _downloadAction(Chapter) : Task.CompletedTask;

    [RelayCommand]
    private void OpenExternal()
    {
        if (!string.IsNullOrWhiteSpace(Chapter.ExternalUrl))
        {
            _openExternalAction(Chapter.ExternalUrl);
        }
    }

    [RelayCommand]
    private Task ToggleReadAsync() => _toggleReadAction(this);

    [RelayCommand]
    private Task MarkPreviousAsReadAsync() => _markPreviousReadAction(this);
}
