using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Full-width MangaDex detail ViewModel displaying cover hero with adaptive tint, metadata,
/// expandable synopsis, paginated chapter list, batch selection/downloads, external chapter launch,
/// and Reader launch strictly normalized into ascending chapter reading order.
/// </summary>
public sealed partial class MangaDexDetailViewModel : ObservableObject, IDisposable
{
    private const int ChapterPageSize = 100;

    private readonly IMangaDexApiClient _apiClient;
    private readonly MangaDexRemoteImageLoader _imageLoader;
    private readonly MangaDexDownloadBridge _downloadBridge;
    private readonly AppSettingsService _settingsService;
    private readonly ThemeService _themeService;
    private readonly Action _goBack;
    private readonly Action<MangaDexManga, IReadOnlyList<MangaDexChapter>, MangaDexChapter> _openChapterInReader;

    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _batchDownloadCts;
    private MangaDexManga _manga;
    private int _nextChapterOffset;
    private bool _disposed;

    [ObservableProperty]
    private Bitmap? _coverBitmap;

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    private string? _author;

    [ObservableProperty]
    private string? _artist;

    [ObservableProperty]
    private string _statusLabel;

    [ObservableProperty]
    private string _ratingLabel;

    [ObservableProperty]
    private bool _isAdultRating;

    [ObservableProperty]
    private string? _yearLabel;

    [ObservableProperty]
    private string? _description;

    [ObservableProperty]
    private bool _isSynopsisExpanded;

    [ObservableProperty]
    private bool _isChaptersAscending;

    [ObservableProperty]
    private bool _isLoadingChapters;

    [ObservableProperty]
    private bool _isLoadingMoreChapters;

    [ObservableProperty]
    private bool _hasMoreChapters;

    [ObservableProperty]
    private int _totalChapterCount;

    [ObservableProperty]
    private bool _isBatchDownloading;

    [ObservableProperty]
    private string? _batchFeedbackText;

    [ObservableProperty]
    private bool _isBatchFeedbackError;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private int _selectedChapterCount;

    public MangaDexDetailViewModel(
        MangaDexManga initialManga,
        IMangaDexApiClient apiClient,
        MangaDexRemoteImageLoader imageLoader,
        MangaDexDownloadBridge downloadBridge,
        AppSettingsService settingsService,
        ThemeService themeService,
        Action goBack,
        Action<MangaDexManga, IReadOnlyList<MangaDexChapter>, MangaDexChapter> openChapterInReader)
    {
        ArgumentNullException.ThrowIfNull(initialManga);
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(imageLoader);
        ArgumentNullException.ThrowIfNull(downloadBridge);
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(goBack);
        ArgumentNullException.ThrowIfNull(openChapterInReader);

        _manga = initialManga;
        _apiClient = apiClient;
        _imageLoader = imageLoader;
        _downloadBridge = downloadBridge;
        _settingsService = settingsService;
        _themeService = themeService;
        _goBack = goBack;
        _openChapterInReader = openChapterInReader;

        _title = initialManga.Title;
        _author = initialManga.Author;
        _artist = initialManga.Artist;
        _statusLabel = initialManga.StatusDisplayLabel;
        _ratingLabel = initialManga.RatingDisplayLabel;
        _isAdultRating = initialManga.IsAdultRating;
        _yearLabel = initialManga.Year?.ToString(CultureInfo.InvariantCulture);
        _description = initialManga.Description;

        SyncTags(initialManga.Tags);
        _downloadBridge.MangaDexDownloadStatesChanged += OnDownloadStatesChanged;

        _ = InitializeAsync();
    }

    public ObservableCollection<string> Tags { get; } = [];
    public ObservableCollection<MangaDexChapterItemViewModel> Chapters { get; } = [];

    public bool HasCover => CoverBitmap is not null;
    public bool HasAuthor => !string.IsNullOrWhiteSpace(Author);
    public bool HasArtist => !string.IsNullOrWhiteSpace(Artist) && !string.Equals(Artist, Author, StringComparison.OrdinalIgnoreCase);
    public bool HasYear => !string.IsNullOrWhiteSpace(YearLabel);
    public bool HasTags => Tags.Count > 0;
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public bool CanExpandSynopsis => HasDescription && Description!.Length > 260;
    public int SynopsisMaxLines => IsSynopsisExpanded ? 0 : 4;
    public string SynopsisToggleLabel => IsSynopsisExpanded ? "Show Less" : "Show More";

    public bool HasChapters => Chapters.Count > 0;
    public bool HasReadableChapters => Chapters.Any(static c => c.IsReadable);
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasBatchFeedback => !string.IsNullOrWhiteSpace(BatchFeedbackText);
    public bool HasSelectedChapters => SelectedChapterCount > 0;
    public bool ShowEmptyChaptersState => !IsLoadingChapters && !HasError && !HasChapters;

    public string ChapterSortLabel => IsChaptersAscending ? "Ascending" : "Descending";
    public string ChapterCountBadgeText => TotalChapterCount > 0
        ? string.Create(CultureInfo.InvariantCulture, $"{TotalChapterCount} {(TotalChapterCount == 1 ? "chapter" : "chapters")}")
        : string.Create(CultureInfo.InvariantCulture, $"{Chapters.Count} {(Chapters.Count == 1 ? "chapter" : "chapters")}");

    public string DownloadSelectedLabel => SelectedChapterCount > 0
        ? string.Create(CultureInfo.InvariantCulture, $"Download Selected ({SelectedChapterCount})")
        : "Download Selected";

    public string SelectAllLabel =>
        Chapters.Any(static c => c.IsReadable && !c.IsSelectedForBatch)
            ? "Select All"
            : "Clear Selection";

    partial void OnCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasCover));
    partial void OnAuthorChanged(string? value)
    {
        OnPropertyChanged(nameof(HasAuthor));
        OnPropertyChanged(nameof(HasArtist));
    }
    partial void OnArtistChanged(string? value) => OnPropertyChanged(nameof(HasArtist));
    partial void OnYearLabelChanged(string? value) => OnPropertyChanged(nameof(HasYear));
    partial void OnDescriptionChanged(string? value)
    {
        OnPropertyChanged(nameof(HasDescription));
        OnPropertyChanged(nameof(CanExpandSynopsis));
    }
    partial void OnIsSynopsisExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(SynopsisMaxLines));
        OnPropertyChanged(nameof(SynopsisToggleLabel));
    }
    partial void OnIsChaptersAscendingChanged(bool value) => OnPropertyChanged(nameof(ChapterSortLabel));
    partial void OnIsLoadingChaptersChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyChaptersState));
    partial void OnTotalChapterCountChanged(int value) => OnPropertyChanged(nameof(ChapterCountBadgeText));
    partial void OnErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ShowEmptyChaptersState));
    }
    partial void OnBatchFeedbackTextChanged(string? value) => OnPropertyChanged(nameof(HasBatchFeedback));
    partial void OnSelectedChapterCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasSelectedChapters));
        OnPropertyChanged(nameof(DownloadSelectedLabel));
        OnPropertyChanged(nameof(SelectAllLabel));
    }

    [RelayCommand]
    private void GoBack() => _goBack();

    [RelayCommand]
    private void ToggleSynopsis() => IsSynopsisExpanded = !IsSynopsisExpanded;

    [RelayCommand]
    private void ToggleChapterSort()
    {
        IsChaptersAscending = !IsChaptersAscending;
        _ = LoadChaptersAsync(reset: true);
    }

    [RelayCommand]
    private void StartReading()
    {
        List<MangaDexChapter> ascendingReadable = GetAscendingReadableChapters();
        if (ascendingReadable.Count == 0)
        {
            return;
        }

        // Start from the earliest readable chapter (Ch. 1).
        _openChapterInReader(_manga, ascendingReadable, ascendingReadable[0]);
    }

    [RelayCommand]
    private void ToggleSelectAllReadable()
    {
        bool anyUnselected = Chapters.Any(static c => c.IsReadable && !c.IsSelectedForBatch);
        foreach (MangaDexChapterItemViewModel item in Chapters)
        {
            if (item.IsReadable)
            {
                item.IsSelectedForBatch = anyUnselected;
            }
        }

        UpdateSelectionCount();
    }

    [RelayCommand]
    private async Task DownloadSelectedAsync()
    {
        if (IsBatchDownloading)
        {
            return;
        }

        List<MangaDexChapter> selected = Chapters
            .Where(static c => c.IsReadable && c.IsSelectedForBatch)
            .Select(static c => c.Chapter)
            .OrderBy(static c => c.SortOrderNumber)
            .ThenBy(static c => c.PublishAtUtc)
            .ToList();

        if (selected.Count == 0)
        {
            return;
        }

        IsBatchDownloading = true;
        IsBatchFeedbackError = false;
        BatchFeedbackText = string.Create(CultureInfo.InvariantCulture, $"Queueing {selected.Count} selected chapter(s)...");

        try
        {
            (int added, int duplicates) = await _downloadBridge
                .EnqueueChaptersBatchAsync(_manga, selected)
                .ConfigureAwait(true);

            foreach (MangaDexChapterItemViewModel item in Chapters)
            {
                item.IsSelectedForBatch = false;
            }

            UpdateSelectionCount();
            BatchFeedbackText = BuildBatchResultMessage(added, duplicates);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.DownloadSelectedAsync", ex, $"MangaId={_manga.Id}");
            IsBatchFeedbackError = true;
            BatchFeedbackText = $"Could not enqueue selected chapters: {ex.Message}";
        }
        finally
        {
            IsBatchDownloading = false;
        }
    }

    [RelayCommand]
    private async Task DownloadAllAsync()
    {
        if (IsBatchDownloading)
        {
            return;
        }

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prevCts = Interlocked.Exchange(ref _batchDownloadCts, nextCts);
        prevCts?.Cancel();
        prevCts?.Dispose();
        CancellationToken ct = nextCts.Token;

        IsBatchDownloading = true;
        IsBatchFeedbackError = false;
        BatchFeedbackText = "Resolving all readable chapters...";

        try
        {
            AppSettings settings = _settingsService.Current;
            IReadOnlyList<MangaDexChapter> allReadable = await _apiClient
                .GetAllReadableChaptersAsync(
                    _manga.Id,
                    settings.MangaDexChapterLanguages,
                    settings.MangaDexContentRatings,
                    ct)
                .ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            if (allReadable.Count == 0)
            {
                IsBatchFeedbackError = true;
                BatchFeedbackText = "No readable chapters matched your MangaDex language and rating settings.";
                return;
            }

            (int added, int duplicates) = await _downloadBridge
                .EnqueueChaptersBatchAsync(_manga, allReadable, ct)
                .ConfigureAwait(true);

            BatchFeedbackText = BuildBatchResultMessage(added, duplicates);
        }
        catch (OperationCanceledException)
        {
            // Cancelled on view exit.
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.DownloadAllAsync", ex, $"MangaId={_manga.Id}");
            IsBatchFeedbackError = true;
            BatchFeedbackText = $"Could not enqueue all chapters: {ex.Message}";
        }
        finally
        {
            if (!_disposed)
            {
                IsBatchDownloading = false;
            }
        }
    }

    [RelayCommand]
    private Task LoadMoreChaptersAsync()
    {
        if (IsLoadingChapters || IsLoadingMoreChapters || !HasMoreChapters)
        {
            return Task.CompletedTask;
        }

        return LoadChaptersAsync(reset: false);
    }

    private async Task InitializeAsync()
    {
        _ = LoadCoverWithAdaptiveTintAsync(_manga.CoverDetailUrl ?? _manga.CoverThumbnailUrl);
        await LoadChaptersAsync(reset: true).ConfigureAwait(true);

        // Refresh full detail metadata in background if description or tags were incomplete.
        if (string.IsNullOrWhiteSpace(_manga.Description) && !_disposed)
        {
            try
            {
                MangaDexManga refreshed = await _apiClient.GetMangaDetailAsync(_manga.Id).ConfigureAwait(true);
                if (!_disposed)
                {
                    _manga = refreshed;
                    Title = refreshed.Title;
                    Author = refreshed.Author;
                    Artist = refreshed.Artist;
                    StatusLabel = refreshed.StatusDisplayLabel;
                    RatingLabel = refreshed.RatingDisplayLabel;
                    IsAdultRating = refreshed.IsAdultRating;
                    YearLabel = refreshed.Year?.ToString(CultureInfo.InvariantCulture);
                    Description = refreshed.Description;
                    SyncTags(refreshed.Tags);
                }
            }
            catch
            {
                // Initial browse card metadata is sufficient; ignore non-critical refresh failures.
            }
        }
    }

    private async Task LoadCoverWithAdaptiveTintAsync(string? coverUrl)
    {
        if (string.IsNullOrWhiteSpace(coverUrl) || _disposed)
        {
            return;
        }

        (Bitmap? bitmap, string? dominantHex) = await _imageLoader
            .LoadWithDominantColorAsync(coverUrl)
            .ConfigureAwait(false);

        if (_disposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (bitmap is not null)
            {
                CoverBitmap = bitmap;
            }

            if (!string.IsNullOrWhiteSpace(dominantHex))
            {
                _themeService.SetDynamicOverride(dominantHex);
            }
        });
    }

    private async Task LoadChaptersAsync(bool reset)
    {
        if (_disposed)
        {
            return;
        }

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prevCts = Interlocked.Exchange(ref _loadCts, nextCts);
        prevCts?.Cancel();
        prevCts?.Dispose();
        CancellationToken ct = nextCts.Token;

        if (reset)
        {
            _nextChapterOffset = 0;
            Chapters.Clear();
            HasMoreChapters = false;
            SelectedChapterCount = 0;
            OnPropertyChanged(nameof(HasChapters));
            OnPropertyChanged(nameof(HasReadableChapters));
            OnPropertyChanged(nameof(ChapterCountBadgeText));
            IsLoadingChapters = true;
        }
        else
        {
            IsLoadingMoreChapters = true;
        }

        ErrorMessage = null;

        try
        {
            AppSettings settings = _settingsService.Current;
            int offset = reset ? 0 : _nextChapterOffset;

            MangaDexPagedResult<MangaDexChapter> result = await _apiClient.GetMangaChaptersAsync(
                mangaId: _manga.Id,
                languages: settings.MangaDexChapterLanguages,
                contentRatings: settings.MangaDexContentRatings,
                ascending: IsChaptersAscending,
                limit: ChapterPageSize,
                offset: offset,
                cancellationToken: ct).ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            foreach (MangaDexChapter chapter in result.Items)
            {
                DownloadJobStatus? status = _downloadBridge.GetChapterDownloadStatus(chapter.Id);
                Chapters.Add(new MangaDexChapterItemViewModel(
                    chapter: chapter,
                    initialDownloadStatus: status,
                    readAction: OpenChapterInReader,
                    downloadAction: DownloadSingleChapterAsync,
                    openExternalAction: OpenExternalUrl,
                    selectionChangedCallback: UpdateSelectionCount));
            }

            TotalChapterCount = result.Total;
            _nextChapterOffset = result.Offset + result.Items.Count;
            HasMoreChapters = result.HasMore && result.Items.Count > 0;

            OnPropertyChanged(nameof(HasChapters));
            OnPropertyChanged(nameof(HasReadableChapters));
            OnPropertyChanged(nameof(ChapterCountBadgeText));
            OnPropertyChanged(nameof(SelectAllLabel));
            OnPropertyChanged(nameof(ShowEmptyChaptersState));
        }
        catch (OperationCanceledException)
        {
            // Superseded by sort toggle or navigation away.
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.LoadChaptersAsync", ex, $"MangaId={_manga.Id}");
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Could not load chapters: {ex.Message}";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoadingChapters = false;
                IsLoadingMoreChapters = false;
                OnPropertyChanged(nameof(ShowEmptyChaptersState));
            }
        }
    }

    private void OpenChapterInReader(MangaDexChapter clickedChapter)
    {
        // Safeguard #2: Always pass readable chapters normalized in ascending reading order
        // (Ch. 1 -> Ch. 2) so Next/Previous Chapter in ReaderView always moves intuitively.
        List<MangaDexChapter> ascendingReadable = GetAscendingReadableChapters();
        if (ascendingReadable.Count == 0)
        {
            return;
        }

        MangaDexChapter target = ascendingReadable.FirstOrDefault(c => string.Equals(c.Id, clickedChapter.Id, StringComparison.OrdinalIgnoreCase))
                                 ?? ascendingReadable[0];

        _openChapterInReader(_manga, ascendingReadable, target);
    }

    private List<MangaDexChapter> GetAscendingReadableChapters() =>
        Chapters
            .Where(static c => c.IsReadable)
            .Select(static c => c.Chapter)
            .OrderBy(static c => c.SortOrderNumber)
            .ThenBy(static c => c.PublishAtUtc)
            .ToList();

    private async Task DownloadSingleChapterAsync(MangaDexChapter chapter)
    {
        try
        {
            await _downloadBridge.EnqueueChapterAsync(_manga, chapter, navigateIfAlreadyActive: true).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.DownloadSingleChapterAsync", ex, $"ChapterId={chapter.Id}");
            IsBatchFeedbackError = true;
            BatchFeedbackText = $"Could not enqueue chapter: {ex.Message}";
        }
    }

    private static void OpenExternalUrl(string externalUrl)
    {
        if (!Uri.TryCreate(externalUrl, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.OpenExternalUrl", ex, $"Url={uri.AbsoluteUri}");
        }
    }

    private void SyncTags(IReadOnlyList<MangaDexTag> tags)
    {
        Tags.Clear();
        foreach (MangaDexTag tag in tags)
        {
            if (!string.IsNullOrWhiteSpace(tag.Name))
            {
                Tags.Add(tag.Name);
            }
        }

        OnPropertyChanged(nameof(HasTags));
    }

    private void UpdateSelectionCount()
    {
        SelectedChapterCount = Chapters.Count(static c => c.IsReadable && c.IsSelectedForBatch);
    }

    private static string BuildBatchResultMessage(int added, int duplicates)
    {
        if (added > 0 && duplicates > 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"Added {added} chapter(s) to Downloader ({duplicates} already active).");
        }

        if (added > 0)
        {
            return added == 1
                ? "Added 1 chapter to Downloader."
                : string.Create(CultureInfo.InvariantCulture, $"Added {added} chapters to Downloader.");
        }

        return duplicates > 0
            ? "All selected chapters are already active in Downloader."
            : "No chapters were queued.";
    }

    private void OnDownloadStatesChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            foreach (MangaDexChapterItemViewModel item in Chapters)
            {
                item.DownloadStatus = _downloadBridge.GetChapterDownloadStatus(item.Chapter.Id);
            }
        }, DispatcherPriority.Background);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _downloadBridge.MangaDexDownloadStatesChanged -= OnDownloadStatesChanged;

        CancellationTokenSource? loadCts = Interlocked.Exchange(ref _loadCts, null);
        loadCts?.Cancel();
        loadCts?.Dispose();

        CancellationTokenSource? batchCts = Interlocked.Exchange(ref _batchDownloadCts, null);
        batchCts?.Cancel();
        batchCts?.Dispose();
    }
}
