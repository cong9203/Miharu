using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Row ViewModel representing a single chapter in <see cref="SeriesDetailsViewModel"/>
/// with page progress, completion state, and quick Mark Read / Unread action.
/// </summary>
public sealed partial class ChapterItemViewModel : ObservableObject
{
    private readonly Action<ChapterItemViewModel> _openChapter;
    private readonly Func<ChapterItemViewModel, Task> _toggleCompleted;

    [ObservableProperty]
    private bool _isCompleted;

    [ObservableProperty]
    private bool _hasPartialProgress;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _pageInfoText = string.Empty;

    public ChapterItemViewModel(
        Chapter chapter,
        ReadingProgress? progress,
        Action<ChapterItemViewModel> openChapter,
        Func<ChapterItemViewModel, Task> toggleCompleted)
    {
        ArgumentNullException.ThrowIfNull(chapter);
        ArgumentNullException.ThrowIfNull(openChapter);
        ArgumentNullException.ThrowIfNull(toggleCompleted);

        Chapter = chapter;
        Progress = progress;
        _openChapter = openChapter;
        _toggleCompleted = toggleCompleted;

        Title = chapter.Title;
        VolumeBadge = string.IsNullOrWhiteSpace(chapter.VolumeName) ? null : chapter.VolumeName.Trim();
        HasVolumeBadge = !string.IsNullOrWhiteSpace(VolumeBadge);

        ApplyProgress(progress);
    }

    public Chapter Chapter { get; }

    public ReadingProgress? Progress { get; private set; }

    public Guid ChapterId => Chapter.Id;

    public string Title { get; }

    public string? VolumeBadge { get; }

    public bool HasVolumeBadge { get; }

    public string ToggleReadTooltip => IsCompleted ? "Mark as unread" : "Mark as read";

    public int ResumePageIndex
    {
        get
        {
            if (Progress is null || Progress.IsCompleted)
            {
                return 0;
            }

            int totalPages = Math.Max(Chapter.PageCount, Progress.TotalPages);
            return totalPages > 0
                ? Math.Clamp(Progress.CurrentPageIndex, 0, totalPages - 1)
                : Math.Max(0, Progress.CurrentPageIndex);
        }
    }

    partial void OnIsCompletedChanged(bool value) => OnPropertyChanged(nameof(ToggleReadTooltip));

    public void ApplyProgress(ReadingProgress? progress)
    {
        Progress = progress;
        int totalPages = Math.Max(Chapter.PageCount, progress?.TotalPages ?? 0);

        if (progress is not null && progress.IsCompleted)
        {
            IsCompleted = true;
            HasPartialProgress = false;
            ProgressPercent = 100.0;
            PageInfoText = totalPages > 0 ? $"Completed · {totalPages} pages" : "Completed";
            return;
        }

        IsCompleted = false;

        if (progress is not null && (progress.CurrentPageIndex > 0 || progress.TotalPages > 0))
        {
            int currentDisplay = totalPages > 0
                ? Math.Clamp(progress.CurrentPageIndex + 1, 1, totalPages)
                : progress.CurrentPageIndex + 1;

            HasPartialProgress = true;
            ProgressPercent = totalPages > 0
                ? Math.Clamp((double)currentDisplay / totalPages * 100.0, 0.0, 100.0)
                : 0.0;
            PageInfoText = totalPages > 0
                ? $"Page {currentDisplay} / {totalPages}"
                : $"Page {currentDisplay}";
            return;
        }

        HasPartialProgress = false;
        ProgressPercent = 0.0;
        PageInfoText = totalPages > 0
            ? $"{totalPages} {(totalPages == 1 ? "page" : "pages")}"
            : "Unread";
    }

    [RelayCommand]
    private void Open() => _openChapter(this);

    [RelayCommand]
    private Task ToggleReadAsync() => _toggleCompleted(this);
}
