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

    partial void OnCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasCover));
    partial void OnAuthorChanged(string? value)
    {
        OnPropertyChanged(nameof(HasAuthor));
        OnPropertyChanged(nameof(HasArtist));
        OnPropertyChanged(nameof(CanFilterByAuthor));
    }
    partial void OnArtistChanged(string? value)
    {
        OnPropertyChanged(nameof(HasArtist));
        OnPropertyChanged(nameof(CanFilterByArtist));
    }
    partial void OnAuthorIdChanged(string? value) => OnPropertyChanged(nameof(CanFilterByAuthor));
    partial void OnArtistIdChanged(string? value) => OnPropertyChanged(nameof(CanFilterByArtist));
    partial void OnRatingTextChanged(string? value) => OnPropertyChanged(nameof(HasRating));
    partial void OnFollowsTextChanged(string? value) => OnPropertyChanged(nameof(HasFollows));
    partial void OnCoversErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasCoversError));
        OnPropertyChanged(nameof(ShowEmptyCoversState));
    }
    partial void OnIsLoadingCoversChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyCoversState));
    partial void OnPreviewCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasPreviewCoverBitmap));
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
    partial void OnIsSavedChanged(bool value) => OnPropertyChanged(nameof(SaveButtonLabel));
    partial void OnIsChaptersAscendingChanged(bool value)
    {
        OnPropertyChanged(nameof(ChapterSortLabel));
        RebuildDisplayedChapters();
    }
    partial void OnIsDeduplicateEnabledChanged(bool value) => RebuildDisplayedChapters();
    partial void OnHideExternalChaptersChanged(bool value) => RebuildDisplayedChapters();
    partial void OnSelectedLanguageFilterChanged(SettingsOptionItem<string> value)
    {
        if (!_isUpdatingFilterOptions)
        {
            RebuildDisplayedChapters();
        }
    }
    partial void OnSelectedGroupFilterChanged(SettingsOptionItem<string> value)
    {
        if (!_isUpdatingFilterOptions)
        {
            RebuildDisplayedChapters();
        }
    }
    partial void OnIsLoadingChaptersChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyChaptersState));
    partial void OnIsLoadingRelatedMangaChanged(bool value) => OnPropertyChanged(nameof(ShowRelatedTabToggle));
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

    [RelayCommand]
    private void FilterByTag(MangaDexTag? tag)
    {
        if (tag is not null && !string.IsNullOrWhiteSpace(tag.Id))
        {
            _filterByTag(tag);
        }
    }

    [RelayCommand]
    private void FilterByAuthor()
    {
        if (CanFilterByAuthor && AuthorId is not null && Author is not null)
        {
            _filterByCreator(AuthorId, Author, false);
        }
    }

    [RelayCommand]
    private void FilterByArtist()
    {
        if (CanFilterByArtist && ArtistId is not null && Artist is not null)
        {
            _filterByCreator(ArtistId, Artist, true);
        }
    }

    [RelayCommand]
    private void OpenCoversModal()
    {
        IsCoversModalOpen = true;
        if (!_coversLoaded && !IsLoadingCovers)
        {
            _ = LoadCoversAsync();
        }
    }

    [RelayCommand]
    private void CloseCoversModal()
    {
        CloseCoverPreview();
        IsCoversModalOpen = false;
    }

    [RelayCommand]
    private Task RetryLoadCoversAsync() => LoadCoversAsync();

    [RelayCommand]
    private void CloseCoverPreview()
    {
        CancellationTokenSource? prev = Interlocked.Exchange(ref _previewCts, null);
        prev?.Cancel();
        prev?.Dispose();

        IsCoverPreviewOpen = false;
        IsLoadingPreviewCover = false;
        PreviewCoverTitle = string.Empty;
        ReplacePreviewBitmap(null);
    }

    [RelayCommand]
    private void ToggleSynopsis() => IsSynopsisExpanded = !IsSynopsisExpanded;

    [RelayCommand]
    private async Task ToggleSaveAsync()
    {
        if (_disposed || IsSaving)
        {
            return;
        }

        IsSaving = true;
        try
        {
            if (IsSaved)
            {
                await _storageRepository.UnsaveMangaAsync(_manga.Id).ConfigureAwait(true);
                IsSaved = false;
                IsAutoDownloadEnabled = false;
            }
            else
            {
                int unreadCount = _allLoadedChapters.Count > 0
                    ? MangaDexChapterDeduplicator.CountUnreadDeduplicatedChapters(
                        _allLoadedChapters,
                        _progressByChapterId,
                        _settingsService.Current.MangaDexChapterLanguages)
                    : 0;

                var record = MangaDexSavedMangaRecord.FromManga(
                    _manga,
                    savedAtUtc: DateTimeOffset.UtcNow,
                    unreadCount: unreadCount,
                    autoDownloadUpdates: false);
                await _storageRepository.SaveMangaAsync(record).ConfigureAwait(true);
                IsSaved = true;
                IsAutoDownloadEnabled = false;
            }

            _syncBus.NotifySavedMangaChanged(_manga.Id);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.ToggleSaveAsync", ex, $"MangaId={_manga.Id}");
            IsBatchFeedbackError = true;
            BatchFeedbackText = $"Could not update saved state: {ex.Message}";
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private async Task ToggleAutoDownloadAsync()
    {
        if (_disposed || !IsSaved || IsUpdatingAutoDownload)
        {
            return;
        }

        IsUpdatingAutoDownload = true;
        bool nextState = !IsAutoDownloadEnabled;
        try
        {
            await _storageRepository.SetMangaAutoDownloadAsync(_manga.Id, nextState).ConfigureAwait(true);
            IsAutoDownloadEnabled = nextState;
            _syncBus.NotifySavedMangaChanged(_manga.Id);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.ToggleAutoDownloadAsync", ex, $"MangaId={_manga.Id}");
            IsBatchFeedbackError = true;
            BatchFeedbackText = $"Could not update auto-download state: {ex.Message}";
        }
        finally
        {
            IsUpdatingAutoDownload = false;
        }
    }

    [RelayCommand]
    private void ToggleChapterSort() => IsChaptersAscending = !IsChaptersAscending;

    [RelayCommand]
    private Task RetryLoadChaptersAsync() => LoadChaptersAsync(reset: true);

    [RelayCommand]
    private void StartReading()
    {
        List<MangaDexChapter> playbackList = GetAscendingReadablePlaybackChapters();
        if (playbackList.Count == 0)
        {
            return;
        }

        (MangaDexChapter target, int startPage) = ResolveResumeTarget(playbackList);
        _openChapterInReader(_manga, playbackList, target, startPage);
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

            if (IsDeduplicateEnabled)
            {
                string? preferredGroup = SelectedGroupFilter?.Value == AllGroupsValue
                    ? null
                    : SelectedGroupFilter?.Value;
                allReadable = MangaDexChapterDeduplicator.Deduplicate(
                    allReadable,
                    settings.MangaDexChapterLanguages,
                    preferredGroup,
                    ascending: true);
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

    private async Task HydrateMangaDetailAsync()
    {
        try
        {
            MangaDexManga refreshed = await _apiClient.GetMangaDetailAsync(_manga.Id).ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            _manga = refreshed;
            Title = refreshed.Title;
            Author = refreshed.Author;
            Artist = refreshed.Artist;
            AuthorId = refreshed.AuthorId;
            ArtistId = refreshed.ArtistId;
            StatusLabel = refreshed.StatusDisplayLabel;
            RatingLabel = refreshed.RatingDisplayLabel;
            IsAdultRating = refreshed.IsAdultRating;
            YearLabel = refreshed.Year?.ToString(CultureInfo.InvariantCulture);
            Description = refreshed.Description;
            SyncTags(refreshed.Tags);

            if (IsSaved)
            {
                await _storageRepository.SaveMangaAsync(
                    MangaDexSavedMangaRecord.FromManga(refreshed, DateTimeOffset.UtcNow)).ConfigureAwait(true);
            }
        }
        catch
        {
            // Cached/initial metadata remains visible cleanly offline.
        }
    }

    private async Task LoadStatisticsAsync()
    {
        try
        {
            MangaDexMangaStatistics? stats = await _apiClient.GetMangaStatisticsAsync(_manga.Id).ConfigureAwait(true);
            if (_disposed || stats is null)
            {
                return;
            }

            RatingText = stats.HasRating ? stats.FormatRating() : null;
            FollowsText = stats.Follows > 0 ? stats.FormatFollows() : null;
        }
        catch
        {
            // Offline or unavailable statistics degrade silently.
        }
    }

    private async Task LoadRelatedMangaAsync(IReadOnlyList<MangaDexRelatedMangaLink> links)
    {
        if (links.Count == 0 || _disposed)
        {
            return;
        }

        IsLoadingRelatedManga = true;
        try
        {
            var limitedLinks = links.Take(20).ToList();
            string[] ids = limitedLinks.Select(static l => l.MangaId).ToArray();
            var relTypeById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (MangaDexRelatedMangaLink link in limitedLinks)
            {
                relTypeById.TryAdd(link.MangaId, link.RelationshipType);
            }

            IReadOnlyList<MangaDexManga> fetched = await _apiClient
                .GetMangaByIdsAsync(ids, _settingsService.Current.MangaDexContentRatings)
                .ConfigureAwait(true);

            if (_disposed)
            {
                return;
            }

            RelatedMangaItems.Clear();
            foreach (MangaDexManga relManga in fetched)
            {
                string relType = relTypeById.TryGetValue(relManga.Id, out string? t) ? t : "related";
                var card = new MangaDexRelatedCardViewModel(
                    new MangaDexRelatedMangaItem(relManga, relType),
                    _imageLoader,
                    _openRelatedManga);
                RelatedMangaItems.Add(card);
            }

            OnPropertyChanged(nameof(HasRelatedManga));
            OnPropertyChanged(nameof(ShowRelatedTabToggle));
            OnPropertyChanged(nameof(RelatedTabLabel));
        }
        catch
        {
            // Offline or rate-limited related fetch degrades silently.
        }
        finally
        {
            if (!_disposed)
            {
                IsLoadingRelatedManga = false;
            }
        }
    }

    private async Task LoadCoversAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prevCts = Interlocked.Exchange(ref _coversCts, nextCts);
        prevCts?.Cancel();
        prevCts?.Dispose();
        CancellationToken ct = nextCts.Token;

        IsLoadingCovers = true;
        CoversErrorMessage = null;
        CoverItems.Clear();
        OnPropertyChanged(nameof(HasCoverItems));
        OnPropertyChanged(nameof(ShowEmptyCoversState));

        try
        {
            IReadOnlyList<MangaDexCoverArt> covers = await _apiClient
                .GetMangaCoversAsync(_manga.Id, limit: 100, ct)
                .ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            // Ensure natural sort order on Volume (Vol. 2 before Vol. 10) preserving locale.
            var sorted = covers
                .OrderBy(static c => string.IsNullOrWhiteSpace(c.Volume))
                .ThenBy(static c => c.Volume ?? string.Empty, NaturalStringComparer.OrdinalIgnoreCase)
                .ThenBy(static c => c.Locale ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (MangaDexCoverArt cover in sorted)
            {
                CoverItems.Add(new MangaDexCoverGalleryItemViewModel(
                    cover,
                    _imageLoader,
                    selected => _ = OpenCoverPreviewAsync(selected)));
            }

            _coversLoaded = true;
            OnPropertyChanged(nameof(HasCoverItems));
            OnPropertyChanged(nameof(ShowEmptyCoversState));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.LoadCoversAsync", ex, $"MangaId={_manga.Id}");
            if (!ct.IsCancellationRequested && !_disposed)
            {
                CoversErrorMessage = $"Could not load volume covers: {ex.Message}";
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsLoadingCovers = false;
            }
        }
    }

    private async Task OpenCoverPreviewAsync(MangaDexCoverArt cover)
    {
        if (_disposed)
        {
            return;
        }

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prevCts = Interlocked.Exchange(ref _previewCts, nextCts);
        prevCts?.Cancel();
        prevCts?.Dispose();
        CancellationToken ct = nextCts.Token;

        ReplacePreviewBitmap(null);
        PreviewCoverTitle = cover.HasLocaleLabel()
            ? $"{cover.VolumeLabel} ({cover.LocaleDisplayLabel})"
            : cover.VolumeLabel;
        IsCoverPreviewOpen = true;
        IsLoadingPreviewCover = true;

        try
        {
            string? url = cover.OriginalUrl ?? cover.MediumUrl ?? cover.ThumbnailUrl;
            Bitmap? decoded = await _imageLoader
                .LoadPreviewBitmapAsync(url, maxDimension: 1600, ct)
                .ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                decoded?.Dispose();
                return;
            }

            ReplacePreviewBitmap(decoded);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoadingPreviewCover = false;
            }
        }
    }

    private void ReplacePreviewBitmap(Bitmap? next)
    {
        Bitmap? previous = PreviewCoverBitmap;
        PreviewCoverBitmap = next;
        if (previous is not null && !ReferenceEquals(previous, next))
        {
            previous.Dispose();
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
            _allLoadedChapters.Clear();
            Chapters.Clear();
            HasMoreChapters = false;
            SelectedChapterCount = 0;
            OnPropertyChanged(nameof(HasChapters));
            OnPropertyChanged(nameof(HasLoadedAnyChapters));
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
                ascending: false,
                limit: ChapterPageSize,
                offset: offset,
                cancellationToken: ct).ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            foreach (MangaDexChapter ch in result.Items)
            {
                if (!_allLoadedChapters.Any(existing => string.Equals(existing.Id, ch.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    _allLoadedChapters.Add(ch);
                }
            }

            TotalChapterCount = result.Total;
            _nextChapterOffset = result.Offset + result.Items.Count;
            HasMoreChapters = result.HasMore && result.Items.Count > 0;

            RefreshFilterOptions();
            RebuildDisplayedChapters();
            await SyncSavedUnreadCountAsync(ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Superseded by navigation away or retry.
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.LoadChaptersAsync", ex, $"MangaId={_manga.Id}");
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Unable to load chapters while offline or unreachable ({ex.Message}).";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoadingChapters = false;
                IsLoadingMoreChapters = false;
                OnPropertyChanged(nameof(HasLoadedAnyChapters));
                OnPropertyChanged(nameof(ShowEmptyChaptersState));
            }
        }
    }

    private void RefreshFilterOptions()
    {
        _isUpdatingFilterOptions = true;
        try
        {
            string prevLang = SelectedLanguageFilter?.Value ?? AllLanguagesValue;
            string prevGroup = SelectedGroupFilter?.Value ?? AllGroupsValue;

            LanguageFilterOptions.Clear();
            LanguageFilterOptions.Add(new SettingsOptionItem<string>(AllLanguagesValue, "All Languages"));
            foreach (string lang in _allLoadedChapters
                .Select(static c => MangaDexLanguage.NormalizeCode(c.TranslatedLanguage))
                .Where(static l => l.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(static l => l, StringComparer.OrdinalIgnoreCase))
            {
                LanguageFilterOptions.Add(new SettingsOptionItem<string>(lang, MangaDexLanguage.GetDisplayLabel(lang)));
            }

            SelectedLanguageFilter = LanguageFilterOptions.FirstOrDefault(
                o => string.Equals(o.Value, prevLang, StringComparison.OrdinalIgnoreCase)) ?? LanguageFilterOptions[0];

            GroupFilterOptions.Clear();
            GroupFilterOptions.Add(new SettingsOptionItem<string>(AllGroupsValue, "All Groups"));
            foreach (string group in _allLoadedChapters
                .Select(static c => string.IsNullOrWhiteSpace(c.ScanlationGroup) ? "No Group" : c.ScanlationGroup.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(static g => g, StringComparer.OrdinalIgnoreCase))
            {
                GroupFilterOptions.Add(new SettingsOptionItem<string>(group, group));
            }

            SelectedGroupFilter = GroupFilterOptions.FirstOrDefault(
                o => string.Equals(o.Value, prevGroup, StringComparison.OrdinalIgnoreCase)) ?? GroupFilterOptions[0];
        }
        finally
        {
            _isUpdatingFilterOptions = false;
        }
    }

    private void RebuildDisplayedChapters()
    {
        if (_disposed)
        {
            return;
        }

        string langFilter = SelectedLanguageFilter?.Value ?? AllLanguagesValue;
        string groupFilter = SelectedGroupFilter?.Value ?? AllGroupsValue;
        IEnumerable<MangaDexChapter> query = _allLoadedChapters;

        if (!string.Equals(langFilter, AllLanguagesValue, StringComparison.Ordinal))
        {
            query = query.Where(c => string.Equals(
                MangaDexLanguage.NormalizeCode(c.TranslatedLanguage),
                langFilter,
                StringComparison.OrdinalIgnoreCase));
        }

        if (!string.Equals(groupFilter, AllGroupsValue, StringComparison.Ordinal))
        {
            query = query.Where(c => string.Equals(
                string.IsNullOrWhiteSpace(c.ScanlationGroup) ? "No Group" : c.ScanlationGroup.Trim(),
                groupFilter,
                StringComparison.OrdinalIgnoreCase));
        }

        if (HideExternalChapters)
        {
            query = query.Where(static c => !c.IsExternalOnly);
        }

        IReadOnlyList<MangaDexChapter> finalChapters;
        if (IsDeduplicateEnabled)
        {
            string? preferredGroup = string.Equals(groupFilter, AllGroupsValue, StringComparison.Ordinal)
                ? null
                : groupFilter;
            finalChapters = MangaDexChapterDeduplicator.Deduplicate(
                query,
                _settingsService.Current.MangaDexChapterLanguages,
                preferredGroup,
                ascending: IsChaptersAscending);
        }
        else
        {
            List<MangaDexChapter> sorted = [.. query];
            sorted.Sort((a, b) => MangaDexChapterDeduplicator.CompareReadingOrder(a, b, IsChaptersAscending));
            finalChapters = sorted;
        }

        Chapters.Clear();
        foreach (MangaDexChapter chapter in finalChapters)
        {
            DownloadJobStatus? status = _downloadBridge.GetChapterDownloadStatus(chapter.Id);
            _progressByChapterId.TryGetValue(chapter.Id, out MangaDexReadingProgress? prog);
            Chapters.Add(new MangaDexChapterItemViewModel(
                chapter: chapter,
                initialDownloadStatus: status,
                initialProgress: prog,
                readAction: OpenChapterInReader,
                downloadAction: DownloadSingleChapterAsync,
                openExternalAction: OpenExternalUrl,
                toggleReadAction: ToggleChapterReadAsync,
                markPreviousReadAction: MarkPreviousChaptersAsReadAsync,
                selectionChangedCallback: UpdateSelectionCount));
        }

        UpdateSelectionCount();
        UpdatePrimaryReadButtonLabel();
        OnPropertyChanged(nameof(HasChapters));
        OnPropertyChanged(nameof(HasReadableChapters));
        OnPropertyChanged(nameof(ChapterCountBadgeText));
        OnPropertyChanged(nameof(SelectAllLabel));
        OnPropertyChanged(nameof(ShowEmptyChaptersState));
    }

    private void OpenChapterInReader(MangaDexChapter clickedChapter)
    {
        List<MangaDexChapter> playbackList = GetAscendingReadablePlaybackChapters();
        if (playbackList.Count == 0)
        {
            return;
        }

        MangaDexChapter target = playbackList.FirstOrDefault(c => string.Equals(c.Id, clickedChapter.Id, StringComparison.OrdinalIgnoreCase))
                                 ?? playbackList[0];

        int startPage = 0;
        if (_progressByChapterId.TryGetValue(target.Id, out MangaDexReadingProgress? prog) &&
            !prog.IsCompleted && prog.LastPageIndex > 0 && target.PageCount > 0)
        {
            startPage = Math.Clamp(prog.LastPageIndex, 0, target.PageCount - 1);
        }

        _openChapterInReader(_manga, playbackList, target, startPage);
    }

    private List<MangaDexChapter> GetAscendingReadablePlaybackChapters()
    {
        IEnumerable<MangaDexChapter> readable = Chapters
            .Where(static c => c.IsReadable)
            .Select(static c => c.Chapter);

        if (IsDeduplicateEnabled)
        {
            string? preferredGroup = SelectedGroupFilter?.Value == AllGroupsValue
                ? null
                : SelectedGroupFilter?.Value;
            return [.. MangaDexChapterDeduplicator.Deduplicate(
                readable,
                _settingsService.Current.MangaDexChapterLanguages,
                preferredGroup,
                ascending: true)];
        }

        List<MangaDexChapter> ordered = [.. readable];
        ordered.Sort((a, b) => MangaDexChapterDeduplicator.CompareReadingOrder(a, b, ascending: true));
        return ordered;
    }

    private (MangaDexChapter Target, int StartPage) ResolveResumeTarget(List<MangaDexChapter> ascendingReadable)
    {
        // 1. Prefer the most recently updated in-progress chapter.
        MangaDexChapter? bestInProgress = null;
        MangaDexReadingProgress? bestInProgressProg = null;

        foreach (MangaDexChapter ch in ascendingReadable)
        {
            if (_progressByChapterId.TryGetValue(ch.Id, out MangaDexReadingProgress? prog) &&
                !prog.IsCompleted && prog.LastPageIndex > 0)
            {
                if (bestInProgressProg is null || prog.UpdatedAtUtc > bestInProgressProg.UpdatedAtUtc)
                {
                    bestInProgress = ch;
                    bestInProgressProg = prog;
                }
            }
        }

        if (bestInProgress is not null && bestInProgressProg is not null)
        {
            int page = bestInProgress.PageCount > 0
                ? Math.Clamp(bestInProgressProg.LastPageIndex, 0, bestInProgress.PageCount - 1)
                : bestInProgressProg.LastPageIndex;
            return (bestInProgress, page);
        }

        // 2. Otherwise pick the first unread chapter after the highest completed chapter.
        int highestCompletedIndex = -1;
        for (int i = 0; i < ascendingReadable.Count; i++)
        {
            if (_progressByChapterId.TryGetValue(ascendingReadable[i].Id, out MangaDexReadingProgress? prog) &&
                prog.IsCompleted)
            {
                highestCompletedIndex = i;
            }
        }

        if (highestCompletedIndex >= 0 && highestCompletedIndex + 1 < ascendingReadable.Count)
        {
            return (ascendingReadable[highestCompletedIndex + 1], 0);
        }

        return (ascendingReadable[0], 0);
    }

    private void UpdatePrimaryReadButtonLabel()
    {
        List<MangaDexChapter> playbackList = GetAscendingReadablePlaybackChapters();
        if (playbackList.Count == 0 || _progressByChapterId.Count == 0)
        {
            PrimaryReadButtonLabel = "Start Reading";
            return;
        }

        bool hasAnyReadOrProgress = playbackList.Any(c =>
            _progressByChapterId.TryGetValue(c.Id, out MangaDexReadingProgress? p) &&
            (p.IsCompleted || p.LastPageIndex > 0));

        if (!hasAnyReadOrProgress)
        {
            PrimaryReadButtonLabel = "Start Reading";
            return;
        }

        (MangaDexChapter target, _) = ResolveResumeTarget(playbackList);
        PrimaryReadButtonLabel = $"Continue {target.ShortChapterLabel}";
    }

    private async Task ToggleChapterReadAsync(MangaDexChapterItemViewModel item)
    {
        bool markCompleted = !item.IsCompleted;
        try
        {
            await _storageRepository.SetChaptersCompletedAsync(
                _manga.Id,
                [(item.Chapter.Id, item.Chapter.PageCount)],
                markCompleted).ConfigureAwait(true);

            MangaDexReadingProgress updated = new(
                MangaId: _manga.Id,
                ChapterId: item.Chapter.Id,
                LastPageIndex: markCompleted && item.Chapter.PageCount > 0 ? item.Chapter.PageCount - 1 : 0,
                TotalPages: item.Chapter.PageCount,
                IsCompleted: markCompleted,
                UpdatedAtUtc: DateTimeOffset.UtcNow);

            _progressByChapterId[item.Chapter.Id] = updated;
            item.ApplyProgress(updated);

            UpdatePrimaryReadButtonLabel();
            await SyncSavedUnreadCountAsync().ConfigureAwait(true);
            _syncBus.NotifyReadingProgressChanged(_manga.Id);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.ToggleChapterReadAsync", ex, $"ChapterId={item.Chapter.Id}");
        }
    }

    private async Task MarkPreviousChaptersAsReadAsync(MangaDexChapterItemViewModel anchor)
    {
        try
        {
            string langFilter = SelectedLanguageFilter?.Value ?? AllLanguagesValue;
            IEnumerable<MangaDexChapter> scope = _allLoadedChapters;

            if (!string.Equals(langFilter, AllLanguagesValue, StringComparison.Ordinal))
            {
                scope = scope.Where(c => string.Equals(
                    MangaDexLanguage.NormalizeCode(c.TranslatedLanguage),
                    langFilter,
                    StringComparison.OrdinalIgnoreCase));
            }

            // Deduplication-safe: mark ALL releases within the active language filter whose logical
            // chapter number is strictly earlier than the anchor (or the exact same chapter order with
            // an earlier publish timestamp when both lack distinct chapter numbers).
            string anchorKey = MangaDexChapterDeduplicator.BuildDeduplicationKey(anchor.Chapter);
            double anchorOrder = anchor.Chapter.SortOrderNumber;
            bool anchorHasNumber = !string.IsNullOrWhiteSpace(anchor.Chapter.ChapterNumber);

            var batch = new List<(string ChapterId, int TotalPages)>();
            foreach (MangaDexChapter ch in scope)
            {
                bool isEarlier;
                if (string.Equals(MangaDexChapterDeduplicator.BuildDeduplicationKey(ch), anchorKey, StringComparison.Ordinal))
                {
                    isEarlier = false;
                }
                else if (anchorHasNumber && !string.IsNullOrWhiteSpace(ch.ChapterNumber))
                {
                    isEarlier = ch.SortOrderNumber < anchorOrder;
                }
                else
                {
                    isEarlier = MangaDexChapterDeduplicator.CompareReadingOrder(ch, anchor.Chapter, ascending: true) < 0;
                }

                if (isEarlier)
                {
                    batch.Add((ch.Id, ch.PageCount));
                }
            }

            if (batch.Count == 0)
            {
                return;
            }

            await _storageRepository.SetChaptersCompletedAsync(_manga.Id, batch, isCompleted: true)
                .ConfigureAwait(true);

            DateTimeOffset now = DateTimeOffset.UtcNow;
            var markedIds = new HashSet<string>(batch.Select(static b => b.ChapterId), StringComparer.OrdinalIgnoreCase);
            foreach ((string chId, int totalPages) in batch)
            {
                _progressByChapterId[chId] = new MangaDexReadingProgress(
                    MangaId: _manga.Id,
                    ChapterId: chId,
                    LastPageIndex: totalPages > 0 ? totalPages - 1 : 0,
                    TotalPages: totalPages,
                    IsCompleted: true,
                    UpdatedAtUtc: now);
            }

            foreach (MangaDexChapterItemViewModel row in Chapters)
            {
                if (markedIds.Contains(row.Chapter.Id))
                {
                    row.ApplyProgress(_progressByChapterId[row.Chapter.Id]);
                }
            }

            UpdatePrimaryReadButtonLabel();
            await SyncSavedUnreadCountAsync().ConfigureAwait(true);
            _syncBus.NotifyReadingProgressChanged(_manga.Id);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.MarkPreviousChaptersAsReadAsync", ex, $"ChapterId={anchor.Chapter.Id}");
        }
    }

    private async Task SyncSavedUnreadCountAsync(CancellationToken ct = default)
    {
        if (!IsSaved || _allLoadedChapters.Count == 0)
        {
            return;
        }

        int unreadCount = MangaDexChapterDeduplicator.CountUnreadDeduplicatedChapters(
            _allLoadedChapters,
            _progressByChapterId,
            _settingsService.Current.MangaDexChapterLanguages);

        await _storageRepository.UpdateSavedMangaUnreadCountAsync(_manga.Id, unreadCount, ct).ConfigureAwait(true);
    }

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

    private static void OpenExternalUrl(string externalUrl) =>
        DesktopShellLauncher.TryOpenExternalUrl(externalUrl, "MangaDexDetailViewModel.OpenExternalUrl");

    private void SyncTags(IReadOnlyList<MangaDexTag> tags)
    {
        Tags.Clear();
        foreach (MangaDexTag tag in tags)
        {
            if (!string.IsNullOrWhiteSpace(tag.Name))
            {
                Tags.Add(tag);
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

file static class MangaDexCoverArtExtensions
{
    public static bool HasLocaleLabel(this MangaDexCoverArt cover) =>
        !string.IsNullOrWhiteSpace(cover.Locale);
}
