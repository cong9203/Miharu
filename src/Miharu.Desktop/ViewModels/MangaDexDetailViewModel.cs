using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;
using Miharu.Core.Sorting;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Full-width MangaDex detail ViewModel displaying cover hero with adaptive tint, Save/Saved toggle,
/// progress-aware <c>Start Reading</c>/<c>Continue Ch. X</c>, inline Language / Scanlation Group /
/// Hide External / Deduplicate controls, batch downloads, Mark Read / Unread, Mark Previous as Read,
/// and offline-safe metadata rendering.
/// </summary>
public sealed partial class MangaDexDetailViewModel : ObservableObject, IDisposable
{
    private const int ChapterPageSize = 100;
    private const string AllLanguagesValue = "__all__";
    private const string AllGroupsValue = "__all__";

    private readonly IMangaDexApiClient _apiClient;
    private readonly MangaDexRemoteImageLoader _imageLoader;
    private readonly MangaDexDownloadBridge _downloadBridge;
    private readonly IMangaDexStorageRepository _storageRepository;
    private readonly MangaDexDataSyncBus _syncBus;
    private readonly AppSettingsService _settingsService;
    private readonly ThemeService _themeService;
    private readonly Action _goBack;
    private readonly Action<MangaDexManga, IReadOnlyList<MangaDexChapter>, MangaDexChapter, int> _openChapterInReader;
    private readonly Action<MangaDexManga> _openRelatedManga;
    private readonly Action<MangaDexTag> _filterByTag;
    private readonly Action<string, string, bool> _filterByCreator;

    private readonly List<MangaDexChapter> _allLoadedChapters = [];
    private Dictionary<string, MangaDexReadingProgress> _progressByChapterId = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _batchDownloadCts;
    private CancellationTokenSource? _coversCts;
    private CancellationTokenSource? _previewCts;
    private MangaDexManga _manga;
    private int _nextChapterOffset;
    private bool _isUpdatingFilterOptions;
    private bool _coversLoaded;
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
    private bool _isSaved;

    [ObservableProperty]
    private bool _isSaving;

    [ObservableProperty]
    private bool _isAutoDownloadEnabled;

    [ObservableProperty]
    private bool _isUpdatingAutoDownload;

    [ObservableProperty]
    private bool _isChaptersAscending;

    [ObservableProperty]
    private bool _isDeduplicateEnabled = true;

    [ObservableProperty]
    private bool _hideExternalChapters;

    [ObservableProperty]
    private SettingsOptionItem<string> _selectedLanguageFilter;

    [ObservableProperty]
    private SettingsOptionItem<string> _selectedGroupFilter;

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

    [ObservableProperty]
    private string _primaryReadButtonLabel = "Start Reading";

    [ObservableProperty]
    private string _backButtonLabel = "MangaDex";

    [ObservableProperty]
    private string? _authorId;

    [ObservableProperty]
    private string? _artistId;

    [ObservableProperty]
    private string? _ratingText;

    [ObservableProperty]
    private string? _followsText;

    [ObservableProperty]
    private bool _isLoadingRelatedManga;

    [ObservableProperty]
    private bool _isShowingRelatedTab;

    [ObservableProperty]
    private bool _isCoversModalOpen;

    [ObservableProperty]
    private bool _isLoadingCovers;

    [ObservableProperty]
    private string? _coversErrorMessage;

    [ObservableProperty]
    private bool _isCoverPreviewOpen;

    [ObservableProperty]
    private string _previewCoverTitle = string.Empty;

    [ObservableProperty]
    private Bitmap? _previewCoverBitmap;

    [ObservableProperty]
    private bool _isLoadingPreviewCover;

    public MangaDexDetailViewModel(
        MangaDexManga initialManga,
        string backButtonLabel,
        IMangaDexApiClient apiClient,
        MangaDexRemoteImageLoader imageLoader,
        MangaDexDownloadBridge downloadBridge,
        IMangaDexStorageRepository storageRepository,
        MangaDexDataSyncBus syncBus,
        AppSettingsService settingsService,
        ThemeService themeService,
        Action goBack,
        Action<MangaDexManga, IReadOnlyList<MangaDexChapter>, MangaDexChapter, int> openChapterInReader,
        Action<MangaDexManga> openRelatedManga,
        Action<MangaDexTag> filterByTag,
        Action<string, string, bool> filterByCreator)
    {
        ArgumentNullException.ThrowIfNull(initialManga);
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(imageLoader);
        ArgumentNullException.ThrowIfNull(downloadBridge);
        ArgumentNullException.ThrowIfNull(storageRepository);
        ArgumentNullException.ThrowIfNull(syncBus);
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(goBack);
        ArgumentNullException.ThrowIfNull(openChapterInReader);
        ArgumentNullException.ThrowIfNull(openRelatedManga);
        ArgumentNullException.ThrowIfNull(filterByTag);
        ArgumentNullException.ThrowIfNull(filterByCreator);

        _manga = initialManga;
        _backButtonLabel = string.IsNullOrWhiteSpace(backButtonLabel) ? "MangaDex" : backButtonLabel;
        _apiClient = apiClient;
        _imageLoader = imageLoader;
        _downloadBridge = downloadBridge;
        _storageRepository = storageRepository;
        _syncBus = syncBus;
        _settingsService = settingsService;
        _themeService = themeService;
        _goBack = goBack;
        _openChapterInReader = openChapterInReader;
        _openRelatedManga = openRelatedManga;
        _filterByTag = filterByTag;
        _filterByCreator = filterByCreator;

        _title = initialManga.Title;
        _author = initialManga.Author;
        _artist = initialManga.Artist;
        _authorId = initialManga.AuthorId;
        _artistId = initialManga.ArtistId;
        _statusLabel = initialManga.StatusDisplayLabel;
        _ratingLabel = initialManga.RatingDisplayLabel;
        _isAdultRating = initialManga.IsAdultRating;
        _yearLabel = initialManga.Year?.ToString(CultureInfo.InvariantCulture);
        _description = initialManga.Description;

        _selectedLanguageFilter = new SettingsOptionItem<string>(AllLanguagesValue, "All Languages");
        _selectedGroupFilter = new SettingsOptionItem<string>(AllGroupsValue, "All Groups");
        LanguageFilterOptions.Add(_selectedLanguageFilter);
        GroupFilterOptions.Add(_selectedGroupFilter);

        SyncTags(initialManga.Tags);
        _downloadBridge.MangaDexDownloadStatesChanged += OnDownloadStatesChanged;
        _syncBus.ReadingProgressChanged += OnReadingProgressChanged;
        _syncBus.SavedMangaChanged += OnSavedMangaChanged;

        _ = InitializeAsync();
    }

    public MangaDexManga CurrentManga => _manga;
    public ObservableCollection<MangaDexTag> Tags { get; } = [];
    public ObservableCollection<MangaDexChapterItemViewModel> Chapters { get; } = [];
    public ObservableCollection<MangaDexRelatedCardViewModel> RelatedMangaItems { get; } = [];
    public ObservableCollection<MangaDexCoverGalleryItemViewModel> CoverItems { get; } = [];
    public ObservableCollection<SettingsOptionItem<string>> LanguageFilterOptions { get; } = [];
    public ObservableCollection<SettingsOptionItem<string>> GroupFilterOptions { get; } = [];

    public bool HasCover => CoverBitmap is not null;
    public bool HasAuthor => !string.IsNullOrWhiteSpace(Author);
    public bool HasArtist => !string.IsNullOrWhiteSpace(Artist) && !string.Equals(Artist, Author, StringComparison.OrdinalIgnoreCase);
    public bool CanFilterByAuthor => HasAuthor && !string.IsNullOrWhiteSpace(AuthorId);
    public bool CanFilterByArtist => HasArtist && !string.IsNullOrWhiteSpace(ArtistId);
    public bool HasRating => !string.IsNullOrWhiteSpace(RatingText);
    public bool HasFollows => !string.IsNullOrWhiteSpace(FollowsText);
    public bool HasRelatedManga => RelatedMangaItems.Count > 0;
    public bool IsShowingChaptersTab => !IsShowingRelatedTab;
    public bool ShowRelatedTabToggle => IsLoadingRelatedManga || HasRelatedManga;
    public string RelatedTabLabel => HasRelatedManga
        ? string.Create(CultureInfo.InvariantCulture, $"Related ({RelatedMangaItems.Count})")
        : "Related";
    public bool HasCoversError => !string.IsNullOrWhiteSpace(CoversErrorMessage);
    public bool HasCoverItems => CoverItems.Count > 0;
    public bool ShowEmptyCoversState => !IsLoadingCovers && !HasCoversError && !HasCoverItems;
    public bool HasPreviewCoverBitmap => PreviewCoverBitmap is not null;
    public bool HasYear => !string.IsNullOrWhiteSpace(YearLabel);
    public bool HasTags => Tags.Count > 0;
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public bool CanExpandSynopsis => HasDescription && Description!.Length > 260;
    public int SynopsisMaxLines => IsSynopsisExpanded ? 0 : 4;
    public string SynopsisToggleLabel => IsSynopsisExpanded ? "Show Less" : "Show More";
    public string SaveButtonLabel => IsSaved ? "Saved" : "Save";

    public bool HasChapters => Chapters.Count > 0;
    public bool HasLoadedAnyChapters => _allLoadedChapters.Count > 0;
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

    partial void OnIsShowingRelatedTabChanged(bool value) => OnPropertyChanged(nameof(IsShowingChaptersTab));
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

    public async Task RefreshProgressAndSaveStateAsync()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            MangaDexSavedMangaRecord? savedRecord = await _storageRepository.GetSavedMangaByIdAsync(_manga.Id).ConfigureAwait(true);
            IReadOnlyDictionary<string, MangaDexReadingProgress> progress = await _storageRepository
                .GetReadingProgressForMangaAsync(_manga.Id)
                .ConfigureAwait(true);

            if (_disposed)
            {
                return;
            }

            IsSaved = savedRecord is not null;
            IsAutoDownloadEnabled = savedRecord?.AutoDownloadUpdates ?? false;
            _progressByChapterId = new Dictionary<string, MangaDexReadingProgress>(progress, StringComparer.OrdinalIgnoreCase);

            foreach (MangaDexChapterItemViewModel item in Chapters)
            {
                _progressByChapterId.TryGetValue(item.Chapter.Id, out MangaDexReadingProgress? prog);
                item.ApplyProgress(prog);
            }

            UpdatePrimaryReadButtonLabel();
        }
        catch
        {
            // Non-critical refresh error.
        }
    }

    [RelayCommand]
    private void GoBack() => _goBack();

    [RelayCommand]
    private void ShowChaptersTab() => IsShowingRelatedTab = false;

    [RelayCommand]
    private void ShowRelatedTab() => IsShowingRelatedTab = true;

    private async Task InitializeAsync()
    {
        IsShowingRelatedTab = false;
        // Load offline-first Saved state & reading progress immediately before hitting network.
        await RefreshProgressAndSaveStateAsync().ConfigureAwait(true);

        if (_disposed)
        {
            return;
        }

        _ = LoadCoverWithAdaptiveTintAsync(_manga.CoverDetailUrl ?? _manga.CoverThumbnailUrl);
        await LoadChaptersAsync(reset: true).ConfigureAwait(true);

        if (_disposed)
        {
            return;
        }

        // Load Rating & Follows statistics asynchronously without blocking initial render.
        _ = LoadStatisticsAsync();

        // Mandatory refinement #1: hydrate offline-opened Saved titles (or entries missing creator IDs / RelatedManga).
        bool needsHydration =
            string.IsNullOrWhiteSpace(_manga.Description) ||
            _manga.Tags.Count == 0 ||
            _manga.RelatedManga is null ||
            (string.IsNullOrWhiteSpace(_manga.AuthorId) && !string.IsNullOrWhiteSpace(_manga.Author)) ||
            (string.IsNullOrWhiteSpace(_manga.ArtistId) && !string.IsNullOrWhiteSpace(_manga.Artist));

        if (needsHydration)
        {
            await HydrateMangaDetailAsync().ConfigureAwait(true);
        }

        if (!_disposed && _manga.RelatedManga is { Count: > 0 })
        {
            _ = LoadRelatedMangaAsync(_manga.RelatedManga);
        }
    }

    private static void OpenExternalUrl(string externalUrl) =>
        DesktopShellLauncher.TryOpenExternalUrl(externalUrl, "MangaDexDetailViewModel.OpenExternalUrl");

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

    private void OnReadingProgressChanged(object? sender, string? mangaId)
    {
        if (_disposed || (mangaId is not null && !string.Equals(mangaId, _manga.Id, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed)
            {
                _ = RefreshProgressAndSaveStateAsync();
            }
        }, DispatcherPriority.Background);
    }

    private void OnSavedMangaChanged(object? sender, string? mangaId)
    {
        if (_disposed || (mangaId is not null && !string.Equals(mangaId, _manga.Id, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        Dispatcher.UIThread.Post(async () =>
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                MangaDexSavedMangaRecord? savedRecord = await _storageRepository.GetSavedMangaByIdAsync(_manga.Id).ConfigureAwait(true);
                IsSaved = savedRecord is not null;
                IsAutoDownloadEnabled = savedRecord?.AutoDownloadUpdates ?? false;
            }
            catch
            {
                // Non-critical sync.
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
        _syncBus.ReadingProgressChanged -= OnReadingProgressChanged;
        _syncBus.SavedMangaChanged -= OnSavedMangaChanged;

        CancellationTokenSource? loadCts = Interlocked.Exchange(ref _loadCts, null);
        loadCts?.Cancel();
        loadCts?.Dispose();

        CancellationTokenSource? batchCts = Interlocked.Exchange(ref _batchDownloadCts, null);
        batchCts?.Cancel();
        batchCts?.Dispose();

        CancellationTokenSource? coversCts = Interlocked.Exchange(ref _coversCts, null);
        coversCts?.Cancel();
        coversCts?.Dispose();

        CancellationTokenSource? previewCts = Interlocked.Exchange(ref _previewCts, null);
        previewCts?.Cancel();
        previewCts?.Dispose();

        ReplacePreviewBitmap(null);
    }
}
