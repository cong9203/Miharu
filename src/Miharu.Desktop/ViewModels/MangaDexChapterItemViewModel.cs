using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Row ViewModel representing a single chapter in <c>MangaDexDetailView</c>, supporting
/// inline Read, Download (with live queue status highlight), multi-select, and External link launch.
/// </summary>
public sealed partial class MangaDexChapterItemViewModel : ObservableObject
{
    private readonly Action<MangaDexChapter> _readAction;
    private readonly Func<MangaDexChapter, Task> _downloadAction;
    private readonly Action<string> _openExternalAction;
    private readonly Action _selectionChangedCallback;

    [ObservableProperty]
    private bool _isSelectedForBatch;

    [ObservableProperty]
    private DownloadJobStatus? _downloadStatus;

    public MangaDexChapterItemViewModel(
        MangaDexChapter chapter,
        DownloadJobStatus? initialDownloadStatus,
        Action<MangaDexChapter> readAction,
        Func<MangaDexChapter, Task> downloadAction,
        Action<string> openExternalAction,
        Action selectionChangedCallback)
    {
        ArgumentNullException.ThrowIfNull(chapter);
        ArgumentNullException.ThrowIfNull(readAction);
        ArgumentNullException.ThrowIfNull(downloadAction);
        ArgumentNullException.ThrowIfNull(openExternalAction);
        ArgumentNullException.ThrowIfNull(selectionChangedCallback);

        Chapter = chapter;
        _downloadStatus = initialDownloadStatus;
        _readAction = readAction;
        _downloadAction = downloadAction;
        _openExternalAction = openExternalAction;
        _selectionChangedCallback = selectionChangedCallback;

        DisplayTitle = chapter.DisplayTitle;
        LanguageCode = MangaDexLanguage.GetCompactCode(chapter.TranslatedLanguage);
        ScanlationGroup = string.IsNullOrWhiteSpace(chapter.ScanlationGroup) ? "No Group" : chapter.ScanlationGroup;
        PageCountLabel = chapter.IsExternalOnly
            ? "External"
            : string.Create(CultureInfo.InvariantCulture, $"{chapter.PageCount}p");
        UploadDateLabel = chapter.PublishAtUtc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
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

    partial void OnIsSelectedForBatchChanged(bool value) => _selectionChangedCallback();

    partial void OnDownloadStatusChanged(DownloadJobStatus? value)
    {
        OnPropertyChanged(nameof(IsDownloadActive));
        OnPropertyChanged(nameof(IsDownloadCompleted));
        OnPropertyChanged(nameof(IsDownloadHighlighted));
        OnPropertyChanged(nameof(DownloadButtonLabel));
        OnPropertyChanged(nameof(DownloadTooltip));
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
}
