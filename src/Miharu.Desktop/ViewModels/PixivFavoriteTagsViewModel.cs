using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
/// ViewModel for Pixiv -> Favorite Tag (app-local SQLite tag list + Pixiv public AJAX Tag Info Card + All-age/R-18 artwork grid).
/// </summary>
public sealed partial class PixivFavoriteTagsViewModel : SectionViewModelBase, IDisposable
{
    private readonly IPixivStorageRepository _storage;
    private readonly IPixivApiClient _apiClient;
    private readonly IPixivAuthService _authService;
    private readonly PixivRemoteImageLoader _imageLoader;
    private readonly ThemeService _themeService;
    private readonly PixivDataSyncBus _syncBus;
    private readonly Action<PixivArtwork?, long> _openArtwork;
    private readonly Action _openPixivSettings;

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
    private PixivAgeFilter _selectedAgeFilter = PixivAgeFilter.AllAge;

    // Tag Info Card (fetched from Pixiv's 2 public AJAX endpoints)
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

    // Artworks Grid State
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

    public PixivFavoriteTagsViewModel(
        IPixivStorageRepository storage,
        IPixivApiClient apiClient,
        IPixivAuthService authService,
        PixivRemoteImageLoader imageLoader,
        ThemeService themeService,
        PixivDataSyncBus syncBus,
        Action<PixivArtwork?, long> openArtwork,
        Action openPixivSettings)
        : base(NavSection.PixivFavoriteTags, "Favorite Tag", "Manage app-local favorite tags and browse matching Pixiv artworks.")
    {
        _storage = storage;
        _apiClient = apiClient;
        _authService = authService;
        _imageLoader = imageLoader;
        _themeService = themeService;
        _syncBus = syncBus;
        _openArtwork = openArtwork;
        _openPixivSettings = openPixivSettings;

        _isGlassTransparencyEnabled = themeService.IsGlassTransparencyEnabled;
        _themeService.ThemeChanged += OnThemeChanged;
        _syncBus.FavoriteTagsChanged += OnFavoriteTagsChanged;
        _syncBus.SavedArtworksChanged += OnSavedArtworksChanged;
        _syncBus.AuthStateChanged += OnAuthStateChanged;
    }

    public ObservableCollection<PixivFavoriteTagChipViewModel> FavoriteTags { get; } = [];
    public ObservableCollection<PixivArtworkCardViewModel> Artworks { get; } = [];

    public bool HasFavoriteTags => FavoriteTags.Count > 0;
    public bool HasSelectedTag => !string.IsNullOrWhiteSpace(SelectedTagName);
    public bool HasTagCover => TagCoverBitmap is not null;
    public bool HasTagTranslatedName => !string.IsNullOrWhiteSpace(TagTranslatedName);
    public bool HasTagDescription => !string.IsNullOrWhiteSpace(TagDescription);
    public bool HasTagArtworkCount => !string.IsNullOrWhiteSpace(TagArtworkCountText);
    public bool HasArtworks => Artworks.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool IsAllAgeSelected => SelectedAgeFilter == PixivAgeFilter.AllAge;
    public bool IsR18Selected => SelectedAgeFilter == PixivAgeFilter.R18;

    public bool ShowEmptyTagsState => !HasFavoriteTags;
    public bool ShowEmptyResultsState => HasSelectedTag && !IsLoading && !RequiresAuth && !HasError && !HasArtworks;

    partial void OnSelectedTagNameChanged(string? value)
    {
        OnPropertyChanged(nameof(HasSelectedTag));
        OnPropertyChanged(nameof(ShowEmptyResultsState));
    }

    partial void OnSelectedAgeFilterChanged(PixivAgeFilter value)
    {
        OnPropertyChanged(nameof(IsAllAgeSelected));
        OnPropertyChanged(nameof(IsR18Selected));

        if (_hasActivated && HasSelectedTag)
        {
            _ = LoadSelectedTagAsync();
        }
    }

    partial void OnTagCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasTagCover));
    partial void OnTagTranslatedNameChanged(string? value) => OnPropertyChanged(nameof(HasTagTranslatedName));
    partial void OnTagDescriptionChanged(string? value) => OnPropertyChanged(nameof(HasTagDescription));
    partial void OnTagArtworkCountTextChanged(string? value) => OnPropertyChanged(nameof(HasTagArtworkCount));

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyResultsState));
    partial void OnRequiresAuthChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyResultsState));
    partial void OnErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ShowEmptyResultsState));
    }

    public void OnActivated()
    {
        if (!_hasActivated)
        {
            _hasActivated = true;
            _ = ReloadTagsAsync();
        }
    }

    [RelayCommand]
    private void SelectAllAge() => SelectedAgeFilter = PixivAgeFilter.AllAge;

    [RelayCommand]
    private void SelectR18() => SelectedAgeFilter = PixivAgeFilter.R18;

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
            var existingIds = Artworks.Select(static a => a.ArtworkId).ToHashSet();

            foreach (PixivArtwork artwork in page.Artworks)
            {
                if (existingIds.Add(artwork.Id))
                {
                    Artworks.Add(new PixivArtworkCardViewModel(
                        artwork,
                        savedIds.Contains(artwork.Id),
                        _imageLoader,
                        _openArtwork,
                        ToggleArtworkSaveAsync));
                }
            }

            _nextUrl = page.NextUrl;
            CanLoadMore = !string.IsNullOrWhiteSpace(_nextUrl);
            OnPropertyChanged(nameof(HasArtworks));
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
            Artworks.Clear();
            ClearTagInfo();
            OnPropertyChanged(nameof(HasFavoriteTags));
            OnPropertyChanged(nameof(ShowEmptyTagsState));
            OnPropertyChanged(nameof(HasArtworks));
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
        PixivAgeFilter ageFilter = SelectedAgeFilter;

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

        // 1. Always fetch Tag Info from Pixiv's 2 public AJAX endpoints in parallel (even before OAuth).
        Task tagInfoTask = LoadTagInfoCoreAsync(tagName, ageFilter, ct);

        // 2. Fetch artworks via App API (requires refresh token).
        if (!_authService.HasRefreshToken)
        {
            Artworks.Clear();
            OnPropertyChanged(nameof(HasArtworks));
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

            Artworks.Clear();
            foreach (PixivArtwork artwork in page.Artworks)
            {
                Artworks.Add(new PixivArtworkCardViewModel(
                    artwork,
                    savedIds.Contains(artwork.Id),
                    _imageLoader,
                    _openArtwork,
                    ToggleArtworkSaveAsync));
            }

            _nextUrl = page.NextUrl;
            CanLoadMore = !string.IsNullOrWhiteSpace(_nextUrl);
            OnPropertyChanged(nameof(HasArtworks));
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
                OnPropertyChanged(nameof(ShowEmptyResultsState));
            }
        }

        await tagInfoTask.ConfigureAwait(true);
    }

    private async Task LoadTagInfoCoreAsync(string tagName, PixivAgeFilter ageFilter, CancellationToken ct)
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
            // Resilient fallback: Tag Info card still displays tag name cleanly.
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoadingTagInfo = false;
            }
        }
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

    private void OnFavoriteTagsChanged(object? sender, EventArgs e)
    {
        if (_hasActivated)
        {
            Dispatcher.UIThread.Post(() => _ = ReloadTagsAsync());
        }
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

        IReadOnlySet<long> savedIds = await _storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);
        foreach (PixivArtworkCardViewModel card in Artworks)
        {
            card.IsSaved = savedIds.Contains(card.ArtworkId);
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

        CancellationTokenSource? cts = Interlocked.Exchange(ref _loadCts, null);
        cts?.Cancel();
        cts?.Dispose();
    }
}
