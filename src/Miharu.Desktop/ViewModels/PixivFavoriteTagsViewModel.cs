using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Pixiv;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Selectable app-local Favorite Tag pill with remove action.
/// </summary>
public sealed partial class PixivFavoriteTagChipViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public PixivFavoriteTagChipViewModel(
        string tagName,
        string? translatedName,
        IRelayCommand selectCommand,
        IRelayCommand removeCommand)
    {
        TagName = tagName;
        TranslatedName = translatedName;
        SelectCommand = selectCommand;
        RemoveCommand = removeCommand;
    }

    public string TagName { get; }
    public string? TranslatedName { get; }
    public string DisplayLabel => !string.IsNullOrWhiteSpace(TranslatedName) && !string.Equals(TranslatedName, TagName, StringComparison.OrdinalIgnoreCase)
        ? $"{TagName} · {TranslatedName}"
        : TagName;

    public IRelayCommand SelectCommand { get; }
    public IRelayCommand RemoveCommand { get; }
}

/// <summary>
/// ViewModel for Pixiv -> Favorite Tag (app-local SQLite tag list + Pixiv public AJAX Tag Info Card + All/R-18 artwork grid/list).
/// </summary>
public sealed partial class PixivFavoriteTagsViewModel : SectionViewModelBase, IPixivBrowseToolbarTarget, IDisposable
{
    private readonly IPixivStorageRepository _storage;
    private readonly IPixivApiClient _apiClient;
    private readonly IPixivAuthService _authService;
    private readonly PixivRemoteImageLoader _imageLoader;
    private readonly ThemeService _themeService;
    private readonly PixivDataSyncBus _syncBus;
    private readonly Action<PixivArtwork?, long> _openArtwork;
    private readonly Action<PixivArtwork?, long> _readArtwork;
    private readonly Action _openPixivSettings;
    private readonly List<PixivArtworkCardViewModel> _rawArtworks = [];

    private CancellationTokenSource? _loadCts;
    private string? _nextUrl;
    private bool _hasActivated;
    private bool _disposed;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    [ObservableProperty]
    private string _newTagInput = string.Empty;

    [ObservableProperty]
    private string? _selectedTagName;

    [ObservableProperty]
    private PixivAgeFilter? _selectedAgeFilter;

    [ObservableProperty]
    private bool _isLoadingTagInfo;

    [ObservableProperty]
    private string? _tagTranslatedName;

    [ObservableProperty]
    private string? _tagDescription;

    [ObservableProperty]
    private string? _tagArtworkCountText;

    [ObservableProperty]
    private Bitmap? _tagCoverBitmap;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isLoadingMore;

    [ObservableProperty]
    private bool _requiresAuth;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _canLoadMore;

    [ObservableProperty]
    private PixivFilterCriteria _activeToolbarFilter = PixivFilterCriteria.Empty;

    [ObservableProperty]
    private PixivSortField _activeSortField = PixivSortField.Default;

    [ObservableProperty]
    private SortDirection _activeSortDirection = SortDirection.Ascending;

    [ObservableProperty]
    private BrowseViewMode _currentViewMode = BrowseViewMode.Large;

    public PixivFavoriteTagsViewModel(
        IPixivStorageRepository storage,
        IPixivApiClient apiClient,
        IPixivAuthService authService,
        PixivRemoteImageLoader imageLoader,
        ThemeService themeService,
        PixivDataSyncBus syncBus,
        Action<PixivArtwork?, long> openArtwork,
        Action<PixivArtwork?, long> readArtwork,
        Action openPixivSettings,
        BrowseViewMode initialViewMode = BrowseViewMode.Large)
        : base(NavSection.Pixiv, "Favorite Tag", "Manage app-local favorite tags and browse matching Pixiv artworks.")
    {
        _storage = storage;
        _apiClient = apiClient;
        _authService = authService;
        _imageLoader = imageLoader;
        _themeService = themeService;
        _syncBus = syncBus;
        _openArtwork = openArtwork;
        _readArtwork = readArtwork;
        _openPixivSettings = openPixivSettings;
        _currentViewMode = initialViewMode;

        _isGlassTransparencyEnabled = themeService.IsGlassTransparencyEnabled;
        _themeService.ThemeChanged += OnThemeChanged;
        _syncBus.FavoriteTagsChanged += OnFavoriteTagsChanged;
        _syncBus.SavedArtworksChanged += OnSavedArtworksChanged;
        _syncBus.AuthStateChanged += OnAuthStateChanged;
        _syncBus.DownloadStatesChanged += OnDownloadStatesChanged;
    }

    public event EventHandler? FilterOptionsChanged;
    public event EventHandler? ToolbarFiltersChanged;

    public ObservableCollection<PixivFavoriteTagChipViewModel> FavoriteTags { get; } = [];
    public ObservableCollection<PixivArtworkCardViewModel> Artworks { get; } = [];

    public string SelectedRatingLabel => SelectedAgeFilter == PixivAgeFilter.R18 ? "R-18" : "All";

    public void SetRatingFromLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return;
        }

        PixivAgeFilter? next = string.Equals(label, "R-18", StringComparison.OrdinalIgnoreCase)
            ? PixivAgeFilter.R18
            : null;
        if (SelectedAgeFilter != next)
        {
            SelectedAgeFilter = next;
        }
    }

    public bool HasFavoriteTags => FavoriteTags.Count > 0;
    public bool HasSelectedTag => !string.IsNullOrWhiteSpace(SelectedTagName);
    public bool HasTagCover => TagCoverBitmap is not null;
    public bool HasTagTranslatedName => !string.IsNullOrWhiteSpace(TagTranslatedName);
    public bool HasTagDescription => !string.IsNullOrWhiteSpace(TagDescription);
    public bool HasTagArtworkCount => !string.IsNullOrWhiteSpace(TagArtworkCountText);
    public bool HasArtworks => Artworks.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasActiveToolbarFilter => ActiveToolbarFilter.HasActiveFilters;

    public bool IsAllSelected => SelectedAgeFilter is null;
    public bool IsR18Selected => SelectedAgeFilter == PixivAgeFilter.R18;

    public bool ShowEmptyTagsState => !HasFavoriteTags;
    public bool ShowFilteredEmptyState => HasSelectedTag && !IsLoading && !RequiresAuth && !HasError && _rawArtworks.Count > 0 && !HasArtworks && HasActiveToolbarFilter;
    public bool ShowEmptyResultsState => HasSelectedTag && !IsLoading && !RequiresAuth && !HasError && _rawArtworks.Count == 0;

    public IReadOnlyList<int> GridSkeletonItems => BrowseViewMetrics.GridSkeletonItems;
    public IReadOnlyList<int> ListSkeletonItems => BrowseViewMetrics.ListSkeletonItems;
    public bool ShowGridSkeleton => IsLoading && !HasArtworks && IsGridView;
    public bool ShowListSkeleton => IsLoading && !HasArtworks && IsListView;

    public bool IsGridView => CurrentViewMode != BrowseViewMode.List;
    public bool IsListView => CurrentViewMode == BrowseViewMode.List;
    public bool IsSmallView => CurrentViewMode == BrowseViewMode.Small;
    public double GridMinItemWidth => BrowseViewMetrics.GetGridMinItemWidth(CurrentViewMode);
    public double GridMaxItemWidth => BrowseViewMetrics.GetGridMaxItemWidth(CurrentViewMode);
    public double GridSpacing => BrowseViewMetrics.GetGridSpacing(CurrentViewMode);

    partial void OnSelectedTagNameChanged(string? value)
    {
        OnPropertyChanged(nameof(HasSelectedTag));
        NotifyVisibilityProperties();
    }

    partial void OnSelectedAgeFilterChanged(PixivAgeFilter? value)
    {
        OnPropertyChanged(nameof(IsAllSelected));
        OnPropertyChanged(nameof(IsR18Selected));
        OnPropertyChanged(nameof(SelectedRatingLabel));
        ToolbarFiltersChanged?.Invoke(this, EventArgs.Empty);

        if (_hasActivated && HasSelectedTag)
        {
            _ = LoadSelectedTagAsync();
        }
    }

    partial void OnTagCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasTagCover));
    partial void OnTagTranslatedNameChanged(string? value) => OnPropertyChanged(nameof(HasTagTranslatedName));
    partial void OnTagDescriptionChanged(string? value) => OnPropertyChanged(nameof(HasTagDescription));
    partial void OnTagArtworkCountTextChanged(string? value) => OnPropertyChanged(nameof(HasTagArtworkCount));

    partial void OnIsLoadingChanged(bool value) => NotifyVisibilityProperties();
    partial void OnRequiresAuthChanged(bool value) => NotifyVisibilityProperties();
    partial void OnErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasError));
        NotifyVisibilityProperties();
    }

    partial void OnCurrentViewModeChanged(BrowseViewMode value)
    {
        bool small = value == BrowseViewMode.Small;
        foreach (PixivArtworkCardViewModel card in _rawArtworks)
        {
            card.IsSmallView = small;
        }

        OnPropertyChanged(nameof(IsGridView));
        OnPropertyChanged(nameof(IsListView));
        OnPropertyChanged(nameof(IsSmallView));
        OnPropertyChanged(nameof(GridMinItemWidth));
        OnPropertyChanged(nameof(GridMaxItemWidth));
        OnPropertyChanged(nameof(GridSpacing));
        NotifyVisibilityProperties();
    }

    public void OnActivated()
    {
        if (!_hasActivated)
        {
            _hasActivated = true;
            _ = ReloadTagsAsync();
        }
    }

    public IReadOnlyList<string> GetFilterAuthorOptions() =>
        PixivBrowseCollectionHelper.ExtractAuthorOptions(_rawArtworks);

    public IReadOnlyList<string> GetFilterTagOptions() =>
        PixivBrowseCollectionHelper.ExtractTagOptions(_rawArtworks);

    public void ApplyToolbarFilter(PixivFilterCriteria criteria)
    {
        ActiveToolbarFilter = criteria ?? PixivFilterCriteria.Empty;
        OnPropertyChanged(nameof(HasActiveToolbarFilter));
        ReprojectArtworks();
    }

    [RelayCommand]
    public void ResetToolbarFilter()
    {
        if (ActiveToolbarFilter.HasActiveFilters)
        {
            ActiveToolbarFilter = PixivFilterCriteria.Empty;
            OnPropertyChanged(nameof(HasActiveToolbarFilter));
            ReprojectArtworks();
        }
    }

    public void SetSort(PixivSortField field, SortDirection direction)
    {
        if (ActiveSortField == field && ActiveSortDirection == direction)
        {
            return;
        }

        ActiveSortField = field;
        ActiveSortDirection = direction;
        ReprojectArtworks();
    }

    public void SetViewMode(BrowseViewMode mode)
    {
        if (CurrentViewMode != mode)
        {
            CurrentViewMode = mode;
        }
    }

    [RelayCommand]
    private void SelectAll() => SelectedAgeFilter = null;

    [RelayCommand]
    private void OpenPixivSettings() => _openPixivSettings();

    [RelayCommand]
    public async Task AddTagAsync()
    {
        string? normalized = PixivUrlParser.NormalizeTagInput(NewTagInput);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return;
        }

        NewTagInput = string.Empty;
        await _storage.AddFavoriteTagAsync(new PixivFavoriteTagRecord(normalized, null, DateTimeOffset.UtcNow)).ConfigureAwait(true);
        SelectedTagName = normalized;
        _syncBus.NotifyFavoriteTagsChanged();
    }

    [RelayCommand]
    private async Task RemoveTagAsync(string tagName)
    {
        await _storage.RemoveFavoriteTagAsync(tagName).ConfigureAwait(true);
        if (string.Equals(SelectedTagName, tagName, StringComparison.OrdinalIgnoreCase))
        {
            SelectedTagName = null;
        }

        _syncBus.NotifyFavoriteTagsChanged();
    }

    [RelayCommand]
    public Task RefreshAsync() => HasSelectedTag ? LoadSelectedTagAsync() : ReloadTagsAsync();

    [RelayCommand]
    public async Task LoadMoreAsync()
    {
        if (_disposed || IsLoading || IsLoadingMore || !CanLoadMore || string.IsNullOrWhiteSpace(_nextUrl) || string.IsNullOrWhiteSpace(SelectedTagName))
        {
            return;
        }

        IsLoadingMore = true;
        try
        {
            PixivArtworkPageResult page = await _apiClient
                .SearchArtworksAsync(SelectedTagName, PixivSearchScope.Tags, SelectedAgeFilter, _nextUrl)
                .ConfigureAwait(true);

            IReadOnlySet<long> savedIds = await _storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);
            var existingIds = _rawArtworks.Select(static a => a.ArtworkId).ToHashSet();
            int nextIndex = _rawArtworks.Count;
            bool directAppend = PixivBrowseCollectionHelper.CanTailAppendDirectly(ActiveToolbarFilter, ActiveSortField, ActiveSortDirection);
            bool isSmall = IsSmallView;

            foreach (PixivArtwork artwork in page.Artworks)
            {
                if (existingIds.Add(artwork.Id))
                {
                    var card = new PixivArtworkCardViewModel(
                        artwork,
                        savedIds.Contains(artwork.Id),
                        _imageLoader,
                        _openArtwork,
                        ToggleArtworkSaveAsync,
                        readArtwork: _readArtwork,
                        originalOrderIndex: nextIndex++,
                        isSmallView: isSmall,
                        downloadBridge: _syncBus.DownloadBridge);
                    _rawArtworks.Add(card);
                    if (directAppend)
                    {
                        Artworks.Add(card);
                    }
                }
            }

            _nextUrl = page.NextUrl;
            CanLoadMore = !string.IsNullOrWhiteSpace(_nextUrl);

            if (!directAppend)
            {
                ReprojectArtworks();
            }
            else
            {
                NotifyVisibilityProperties();
            }

            FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsLoadingMore = false;
        }
    }

    private async Task ReloadTagsAsync()
    {
        if (_disposed)
        {
            return;
        }

        IReadOnlyList<PixivFavoriteTagRecord> records = await _storage.GetFavoriteTagsAsync().ConfigureAwait(true);
        if (_disposed)
        {
            return;
        }

        if (records.Count == 0)
        {
            FavoriteTags.Clear();
            SelectedTagName = null;
            _rawArtworks.Clear();
            Artworks.Clear();
            ClearTagInfo();
            OnPropertyChanged(nameof(HasFavoriteTags));
            OnPropertyChanged(nameof(ShowEmptyTagsState));
            NotifyVisibilityProperties();
            FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (string.IsNullOrWhiteSpace(SelectedTagName) || !records.Any(r => string.Equals(r.TagName, SelectedTagName, StringComparison.OrdinalIgnoreCase)))
        {
            SelectedTagName = records[0].TagName;
        }

        FavoriteTags.Clear();
        foreach (PixivFavoriteTagRecord record in records)
        {
            string tag = record.TagName;
            FavoriteTags.Add(new PixivFavoriteTagChipViewModel(
                tag,
                record.TranslatedName,
                new RelayCommand(() => SelectTag(tag)),
                new AsyncRelayCommand(() => RemoveTagAsync(tag)))
            {
                IsSelected = string.Equals(tag, SelectedTagName, StringComparison.OrdinalIgnoreCase)
            });
        }

        OnPropertyChanged(nameof(HasFavoriteTags));
        OnPropertyChanged(nameof(ShowEmptyTagsState));

        await LoadSelectedTagAsync().ConfigureAwait(true);
    }

    private void SelectTag(string tagName)
    {
        if (string.Equals(SelectedTagName, tagName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        SelectedTagName = tagName;
        foreach (PixivFavoriteTagChipViewModel chip in FavoriteTags)
        {
            chip.IsSelected = string.Equals(chip.TagName, tagName, StringComparison.OrdinalIgnoreCase);
        }

        _ = LoadSelectedTagAsync();
    }

    private async Task LoadSelectedTagAsync()
    {
        if (_disposed || string.IsNullOrWhiteSpace(SelectedTagName))
        {
            return;
        }

        string tagName = SelectedTagName;
        PixivAgeFilter? ageFilter = SelectedAgeFilter;

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prev = Interlocked.Exchange(ref _loadCts, nextCts);
        prev?.Cancel();
        prev?.Dispose();
        CancellationToken ct = nextCts.Token;

        IsLoading = true;
        IsLoadingTagInfo = true;
        ErrorMessage = null;
        RequiresAuth = false;
        _nextUrl = null;
        CanLoadMore = false;
        ClearTagInfo();

        Task tagInfoTask = LoadTagInfoCoreAsync(tagName, ageFilter, ct);

        if (!_authService.HasRefreshToken)
        {
            _rawArtworks.Clear();
            Artworks.Clear();
            NotifyVisibilityProperties();
            FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
            RequiresAuth = true;
            IsLoading = false;
            await tagInfoTask.ConfigureAwait(true);
            return;
        }

        try
        {
            PixivArtworkPageResult page = await _apiClient
                .SearchArtworksAsync(tagName, PixivSearchScope.Tags, ageFilter, cancellationToken: ct)
                .ConfigureAwait(true);

            IReadOnlySet<long> savedIds = await _storage.GetSavedArtworkIdsAsync(ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            _rawArtworks.Clear();
            int orderIndex = 0;
            bool isSmall = IsSmallView;
            foreach (PixivArtwork artwork in page.Artworks)
            {
                _rawArtworks.Add(new PixivArtworkCardViewModel(
                    artwork,
                    savedIds.Contains(artwork.Id),
                    _imageLoader,
                    _openArtwork,
                    ToggleArtworkSaveAsync,
                    readArtwork: _readArtwork,
                    originalOrderIndex: orderIndex++,
                    isSmallView: isSmall,
                    downloadBridge: _syncBus.DownloadBridge));
            }

            _nextUrl = page.NextUrl;
            CanLoadMore = !string.IsNullOrWhiteSpace(_nextUrl);
            ReprojectArtworks();
            FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            // Superseded.
        }
        catch (PixivApiException ex)
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                RequiresAuth = ex.IsAuthenticationRequired;
                ErrorMessage = ex.IsAuthenticationRequired ? null : ex.Message;
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("PixivFavoriteTagsViewModel.LoadSelectedTagAsync", ex);
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Could not load tag artworks: {ex.Message}";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoading = false;
                NotifyVisibilityProperties();
            }
        }

        await tagInfoTask.ConfigureAwait(true);
    }

    private async Task LoadTagInfoCoreAsync(string tagName, PixivAgeFilter? ageFilter, CancellationToken ct)
    {
        try
        {
            PixivTagInfo info = await _apiClient.GetTagInfoAsync(tagName, ageFilter, ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            TagTranslatedName = !string.IsNullOrWhiteSpace(info.TranslatedName)
                && !string.Equals(info.TranslatedName, info.TagName, StringComparison.OrdinalIgnoreCase)
                ? info.TranslatedName
                : null;
            TagDescription = info.Description;
            TagArtworkCountText = info.TotalArtworkCount.HasValue
                ? $"{info.TotalArtworkCount.Value.ToString("N0", CultureInfo.InvariantCulture)} artworks"
                : null;

            if (!string.IsNullOrWhiteSpace(info.CoverImageUrl))
            {
                Bitmap? cover = await _imageLoader.LoadAsync(info.CoverImageUrl, ct).ConfigureAwait(true);
                if (!ct.IsCancellationRequested && !_disposed)
                {
                    TagCoverBitmap = cover;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // Resilient fallback.
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoadingTagInfo = false;
            }
        }
    }

    private void ReprojectArtworks()
    {
        PixivBrowseCollectionHelper.Project(
            _rawArtworks,
            Artworks,
            ActiveToolbarFilter,
            ActiveSortField,
            ActiveSortDirection,
            IsSmallView);
        NotifyVisibilityProperties();
    }

    private void NotifyVisibilityProperties()
    {
        OnPropertyChanged(nameof(HasArtworks));
        OnPropertyChanged(nameof(ShowEmptyResultsState));
        OnPropertyChanged(nameof(ShowFilteredEmptyState));
        OnPropertyChanged(nameof(ShowGridSkeleton));
        OnPropertyChanged(nameof(ShowListSkeleton));
    }

    private void ClearTagInfo()
    {
        TagTranslatedName = null;
        TagDescription = null;
        TagArtworkCountText = null;
        TagCoverBitmap = null;
    }

    private async Task ToggleArtworkSaveAsync(PixivArtworkCardViewModel card)
    {
        try
        {
            if (card.IsSaved)
            {
                await _storage.RemoveSavedArtworkAsync(card.ArtworkId).ConfigureAwait(true);
                card.IsSaved = false;
            }
            else
            {
                await _storage.SaveArtworkAsync(card.ToSavedRecord()).ConfigureAwait(true);
                card.IsSaved = true;
            }

            _syncBus.NotifySavedArtworksChanged();
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("PixivFavoriteTagsViewModel.ToggleArtworkSaveAsync", ex, $"ArtworkId={card.ArtworkId}");
        }
    }

    private void OnFavoriteTagsChanged(object? sender, EventArgs e)
    {
        if (_hasActivated)
        {
            Dispatcher.UIThread.Post(() => _ = ReloadTagsAsync());
        }
    }

    private void OnDownloadStatesChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || _syncBus.DownloadBridge is not { } bridge)
            {
                return;
            }

            foreach (PixivArtworkCardViewModel card in _rawArtworks)
            {
                card.DownloadStatus = bridge.GetArtworkDownloadStatus(card.ArtworkId);
            }
        });
    }

    private void OnSavedArtworksChanged(object? sender, EventArgs e)
    {
        if (_hasActivated)
        {
            Dispatcher.UIThread.Post(() => _ = SyncSavedStatesAsync());
        }
    }

    private async Task SyncSavedStatesAsync()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            IReadOnlySet<long> savedIds = await _storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            foreach (PixivArtworkCardViewModel card in _rawArtworks)
            {
                card.IsSaved = savedIds.Contains(card.ArtworkId);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("PixivFavoriteTagsViewModel.SyncSavedStatesAsync", ex);
        }
    }

    private void OnAuthStateChanged(object? sender, EventArgs e)
    {
        if (_hasActivated && HasSelectedTag)
        {
            Dispatcher.UIThread.Post(() => _ = LoadSelectedTagAsync());
        }
    }

    private void OnThemeChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _themeService.ThemeChanged -= OnThemeChanged;
        _syncBus.FavoriteTagsChanged -= OnFavoriteTagsChanged;
        _syncBus.SavedArtworksChanged -= OnSavedArtworksChanged;
        _syncBus.AuthStateChanged -= OnAuthStateChanged;
        _syncBus.DownloadStatesChanged -= OnDownloadStatesChanged;

        CancellationTokenSource? cts = Interlocked.Exchange(ref _loadCts, null);
        cts?.Cancel();
        cts?.Dispose();
    }
}
