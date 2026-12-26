using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Card ViewModel for the Continue Reading shelf, displaying series/chapter titles,
/// current page progress, relative last-read timestamp, and cached cover art.
/// </summary>
public sealed partial class ContinueReadingCardViewModel : ObservableObject
{
    private readonly Action<ContinueReadingCardViewModel> _resumeChapter;

    [ObservableProperty]
    private Bitmap? _coverBitmap;

    public ContinueReadingCardViewModel(
        ContinueReadingItem item,
        Action<ContinueReadingCardViewModel> resumeChapter)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(resumeChapter);

        _resumeChapter = resumeChapter;
        Item = item;
        SeriesId = item.Series.Id;
        ChapterId = item.Chapter.Id;
        SeriesTitle = item.Series.Title;
        ChapterTitle = item.Chapter.Title;
        CoverPath = item.Series.CoverPath;

        int totalPages = Math.Max(item.Progress.TotalPages, item.Chapter.PageCount);
        int currentPageDisplay = totalPages > 0
            ? Math.Clamp(item.Progress.CurrentPageIndex + 1, 1, totalPages)
            : item.Progress.CurrentPageIndex + 1;

        PageProgressText = totalPages > 0
            ? $"Page {currentPageDisplay} of {totalPages}"
            : $"Page {currentPageDisplay}";

        ProgressPercent = totalPages > 0
            ? Math.Clamp((double)currentPageDisplay / totalPages * 100.0, 0.0, 100.0)
            : 0.0;

        LastReadText = FormatRelativeTime(item.Progress.LastReadAtUtc);
    }

    public ContinueReadingItem Item { get; }

    public Guid SeriesId { get; }

    public Guid ChapterId { get; }

    public string SeriesTitle { get; }

    public string ChapterTitle { get; }

    public string? CoverPath { get; }

    public string PageProgressText { get; }

    public double ProgressPercent { get; }

    public string LastReadText { get; }

    public bool HasCover => CoverBitmap is not null;

    partial void OnCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasCover));

    public async Task LoadCoverAsync(AsyncCoverImageLoader coverLoader, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(CoverPath))
        {
            return;
        }

        Bitmap? bitmap = await coverLoader.LoadAsync(CoverPath, cancellationToken).ConfigureAwait(false);
        if (bitmap is null || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                CoverBitmap = bitmap;
            }
        });
    }

    [RelayCommand]
    private void Resume() => _resumeChapter(this);

    private static string FormatRelativeTime(DateTimeOffset utcTime)
    {
        TimeSpan elapsed = DateTimeOffset.UtcNow - utcTime;
        if (elapsed.TotalMinutes < 1)
        {
            return "Just now";
        }

        if (elapsed.TotalHours < 1)
        {
            return $"{(int)elapsed.TotalMinutes}m ago";
        }

        if (elapsed.TotalDays < 1)
        {
            return $"{(int)elapsed.TotalHours}h ago";
        }

        if (elapsed.TotalDays < 2)
        {
            return "Yesterday";
        }

        if (elapsed.TotalDays < 7)
        {
            return $"{(int)elapsed.TotalDays}d ago";
        }

        return utcTime.ToLocalTime().ToString("MMM d", CultureInfo.CurrentCulture);
    }
}
