using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.MangaDex;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Row ViewModel for a cached chapter update entry inside <c>MangaDexView</c>'s <c>Updates</c> tab.
/// </summary>
public sealed partial class MangaDexUpdateItemViewModel : ObservableObject
{
    private readonly MangaDexRemoteImageLoader _imageLoader;
    private readonly Action<MangaDexUpdateEntry> _openMangaAction;
    private readonly Action<MangaDexUpdateEntry> _readChapterAction;
    private readonly Action<string> _openExternalAction;
    private bool _coverLoadStarted;

    [ObservableProperty]
    private Bitmap? _coverBitmap;

    [ObservableProperty]
    private bool _isCompleted;

    public MangaDexUpdateItemViewModel(
        MangaDexUpdateEntry entry,
        bool isCompleted,
        MangaDexRemoteImageLoader imageLoader,
        Action<MangaDexUpdateEntry> openMangaAction,
        Action<MangaDexUpdateEntry> readChapterAction,
        Action<string> openExternalAction)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(imageLoader);
        ArgumentNullException.ThrowIfNull(openMangaAction);
        ArgumentNullException.ThrowIfNull(readChapterAction);
        ArgumentNullException.ThrowIfNull(openExternalAction);

        Entry = entry;
        _isCompleted = isCompleted;
        _imageLoader = imageLoader;
        _openMangaAction = openMangaAction;
        _readChapterAction = readChapterAction;
        _openExternalAction = openExternalAction;

        MangaTitle = entry.MangaTitle;
        ChapterLabel = entry.DisplayTitle;
        LanguageCode = MangaDexLanguage.GetCompactCode(entry.TranslatedLanguage);
        ScanlationGroup = string.IsNullOrWhiteSpace(entry.ScanlationGroup) ? "No Group" : entry.ScanlationGroup;
        PublishDateLabel = FormatRelativeDate(entry.PublishAtUtc);
        MetadataLine = $"{ScanlationGroup} · {PublishDateLabel}";
    }

    public MangaDexUpdateEntry Entry { get; }
    public string MangaTitle { get; }
    public string ChapterLabel { get; }
    public string LanguageCode { get; }
    public string ScanlationGroup { get; }
    public string PublishDateLabel { get; }
    public string MetadataLine { get; }

    public bool IsExternalOnly => Entry.IsExternalOnly;
    public bool IsReadable => !Entry.IsExternalOnly;
    public bool HasCover => CoverBitmap is not null;
    public double RowOpacity => IsCompleted ? 0.65 : 1.0;

    partial void OnCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasCover));
    partial void OnIsCompletedChanged(bool value) => OnPropertyChanged(nameof(RowOpacity));

    public void EnsureCoverLoaded()
    {
        if (_coverLoadStarted || string.IsNullOrWhiteSpace(Entry.MangaCoverUrl))
        {
            return;
        }

        _coverLoadStarted = true;
        _ = LoadCoverAsync(Entry.MangaCoverUrl);
    }

    [RelayCommand]
    private void OpenManga() => _openMangaAction(Entry);

    [RelayCommand]
    private void ReadChapter()
    {
        if (IsReadable)
        {
            _readChapterAction(Entry);
        }
    }

    [RelayCommand]
    private void OpenExternal()
    {
        if (!string.IsNullOrWhiteSpace(Entry.ExternalUrl))
        {
            _openExternalAction(Entry.ExternalUrl);
        }
    }

    private async Task LoadCoverAsync(string coverUrl)
    {
        Bitmap? bitmap = await _imageLoader.LoadAsync(coverUrl).ConfigureAwait(false);
        if (bitmap is not null)
        {
            Dispatcher.UIThread.Post(() => CoverBitmap = bitmap, DispatcherPriority.Background);
        }
    }

    internal static string FormatRelativeDate(DateTimeOffset utcTime)
    {
        TimeSpan elapsed = DateTimeOffset.UtcNow - utcTime.ToUniversalTime();
        if (elapsed < TimeSpan.FromMinutes(1))
        {
            return "Just now";
        }

        if (elapsed < TimeSpan.FromHours(1))
        {
            return string.Create(CultureInfo.InvariantCulture, $"{(int)elapsed.TotalMinutes}m ago");
        }

        if (elapsed < TimeSpan.FromDays(1))
        {
            return string.Create(CultureInfo.InvariantCulture, $"{(int)elapsed.TotalHours}h ago");
        }

        if (elapsed < TimeSpan.FromDays(30))
        {
            return string.Create(CultureInfo.InvariantCulture, $"{(int)elapsed.TotalDays}d ago");
        }

        return utcTime.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
