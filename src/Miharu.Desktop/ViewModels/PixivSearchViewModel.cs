using System.Collections.ObjectModel;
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
/// Card ViewModel for an artist returned by Pixiv artist search.
/// </summary>
public sealed partial class PixivArtistCardViewModel : ObservableObject
{
    private readonly PixivRemoteImageLoader _imageLoader;
    private readonly Action<long, PixivArtistSummary?> _openArtist;
    private readonly Func<PixivArtistCardViewModel, Task> _toggleSave;

    [ObservableProperty]
    private Bitmap? _avatarBitmap;

    [ObservableProperty]
    private bool _isSaved;

    public PixivArtistCardViewModel(
        PixivArtistSummary artist,
        bool isSaved,
        PixivRemoteImageLoader imageLoader,
        Action<long, PixivArtistSummary?> openArtist,
        Func<PixivArtistCardViewModel, Task> toggleSave)
    {
        Artist = artist;
        _isSaved = isSaved;
        _imageLoader = imageLoader;
        _openArtist = openArtist;
        _toggleSave = toggleSave;

        if (!string.IsNullOrWhiteSpace(artist.AvatarUrl))
        {
            _ = LoadAvatarAsync(artist.AvatarUrl);
        }
    }

    public PixivArtistSummary Artist { get; }
    public long ArtistId => Artist.Id;
    public string Name => Artist.Name;
    public string AccountHandle => string.IsNullOrWhiteSpace(Artist.Account) ? string.Empty : $"@{Artist.Account}";
    public bool HasAvatar => AvatarBitmap is not null;
    public string SaveLabel => IsSaved ? "Saved" : "Save Artist";

    partial void OnAvatarBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasAvatar));
    partial void OnIsSavedChanged(bool value) => OnPropertyChanged(nameof(SaveLabel));

    [RelayCommand]
    private void Open() => _openArtist(Artist.Id, Artist);

    [RelayCommand]
    private Task ToggleSaveAsync() => _toggleSave(this);

    private async Task LoadAvatarAsync(string url)
    {
        Bitmap? bmp = await _imageLoader.LoadAsync(url).ConfigureAwait(false);
        if (bmp is not null)
        {
            Dispatcher.UIThread.Post(() => AvatarBitmap = bmp);
        }
    }
}

/// <summary>
/// ViewModel displaying Pixiv online search results (Tags, Title, or Artist scope) triggered from the Top Card,
/// with dynamic client-side filter/sort and Large/Small/List view modes for artwork results.
/// </summary>
public sealed partial class PixivSearchViewModel : PixivBrowseViewModelBase
{
    private readonly Action<long, PixivArtistSummary?> _openArtist;
    private readonly List<PixivArtworkCardViewModel> _rawArtworks = [];

    [ObservableProperty]
    private string _activeQuery = string.Empty;

    [ObservableProperty]
    private PixivSearchScope _activeScope = PixivSearchScope.Tags;

    [ObservableProperty]
    private PixivAgeFilter? _selectedAgeFilter;

    public PixivSearchViewModel(
        IPixivApiClient apiClient,
        IPixivAuthService authService,
        IPixivStorageRepository storage,
        PixivRemoteImageLoader imageLoader,
        ThemeService themeService,
        PixivDataSyncBus syncBus,
        Action<PixivArtwork?, long> openArtwork,
        Action<PixivArtwork?, long> readArtwork,
        Action<long, PixivArtistSummary?> openArtist,
        Action openPixivSettings,
        BrowseViewMode initialViewMode = BrowseViewMode.Large)
        : base(
            "Pixiv Search",
            "Online Pixiv search results.",
            apiClient,
            authService,
            storage,
            imageLoader,
            themeService,
            syncBus,
            openArtwork,
            readArtwork,
            openPixivSettings,
            initialViewMode)
    {
        _openArtist = openArtist;
        SyncBus.SavedArtistsChanged += OnSavedArtistsChanged;
    }

    public event EventHandler? ToolbarFiltersChanged;
    public event EventHandler? ExitSearchRequested;

    public ObservableCollection<PixivArtworkCardViewModel> Artworks { get; } = [];
    public ObservableCollection<PixivArtistCardViewModel> Artists { get; } = [];

    public bool IsArtistSearch => ActiveScope == PixivSearchScope.Artist;
    public bool IsArtworkSearch => !IsArtistSearch;
    public bool IsAllSelected => SelectedAgeFilter is null;
    public bool IsR18Selected => SelectedAgeFilter == PixivAgeFilter.R18;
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

    public bool HasArtworks => Artworks.Count > 0;
    public bool HasArtists => Artists.Count > 0;
    public bool ShowFilteredEmptyState => IsArtworkSearch && !IsLoading && !RequiresAuth && !HasError && _rawArtworks.Count > 0 && !HasArtworks && HasActiveToolbarFilter;
    public bool ShowEmptyState => !IsLoading && !RequiresAuth && !HasError && (IsArtistSearch ? !HasArtists : _rawArtworks.Count == 0);

    public bool ShowGridSkeleton => IsLoading && !HasArtworks && !HasArtists && IsGridView;
    public bool ShowListSkeleton => IsLoading && !HasArtworks && !HasArtists && IsListView;

    public bool IsArtworkGridVisible => IsArtworkSearch && IsGridView;
    public bool IsArtworkListVisible => IsArtworkSearch && IsListView;

    public string HeaderTitle => string.IsNullOrWhiteSpace(ActiveQuery)
        ? "Pixiv Search"
        : $"Search results for '{ActiveQuery}'";

    public string ScopeBadgeLabel => ActiveScope switch
    {
        PixivSearchScope.Title => "Title",
        PixivSearchScope.Artist => "Artist",
        _ => "Tags"
    };

    [RelayCommand]
    private void ExitSearch() => ExitSearchRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    public Task RefreshAsync() => string.IsNullOrWhiteSpace(ActiveQuery)
        ? Task.CompletedTask
        : ExecuteSearchAsync(ActiveQuery, ActiveScope);

    [RelayCommand]
    private void SelectAll() => SelectedAgeFilter = null;

    partial void OnActiveQueryChanged(string value) => OnPropertyChanged(nameof(HeaderTitle));

    partial void OnActiveScopeChanged(PixivSearchScope value)
    {
        OnPropertyChanged(nameof(IsArtistSearch));
        OnPropertyChanged(nameof(IsArtworkSearch));
        OnPropertyChanged(nameof(IsArtworkGridVisible));
        OnPropertyChanged(nameof(IsArtworkListVisible));
        OnPropertyChanged(nameof(ScopeBadgeLabel));
        ToolbarFiltersChanged?.Invoke(this, EventArgs.Empty);
        NotifyVisibilityProperties();
    }

    partial void OnSelectedAgeFilterChanged(PixivAgeFilter? value)
    {
        OnPropertyChanged(nameof(IsAllSelected));
        OnPropertyChanged(nameof(IsR18Selected));
        OnPropertyChanged(nameof(SelectedRatingLabel));
        ToolbarFiltersChanged?.Invoke(this, EventArgs.Empty);

        if (!string.IsNullOrWhiteSpace(ActiveQuery) && IsArtworkSearch)
        {
            _ = ExecuteSearchAsync(ActiveQuery, ActiveScope);
        }
    }

    protected override void OnCurrentViewModeUpdated(BrowseViewMode value)
    {
        OnPropertyChanged(nameof(IsArtworkGridVisible));
        OnPropertyChanged(nameof(IsArtworkListVisible));
    }

    public async Task ExecuteSearchAsync(string query, PixivSearchScope scope)
    {
        if (IsDisposed)
        {
            return;
        }

        string trimmed = query?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return;
        }

        ActiveQuery = trimmed;
        ActiveScope = scope;

        CancellationTokenSource nextCts = ResetLoadCts();
        CancellationToken ct = nextCts.Token;

        IsLoading = true;
        ErrorMessage = null;
        RequiresAuth = false;
        NextUrl = null;
        CanLoadMore = false;
        _rawArtworks.Clear();
        Artworks.Clear();
        Artists.Clear();
        NotifyVisibilityProperties();

        if (!AuthService.HasRefreshToken)
        {
            RequiresAuth = true;
            IsLoading = false;
            RaiseFilterOptionsChanged();
            return;
        }

        try
        {
            if (scope == PixivSearchScope.Artist)
            {
                PixivArtistSearchResult result = await ApiClient.SearchArtistsAsync(trimmed, cancellationToken: ct).ConfigureAwait(true);
                IReadOnlySet<long> savedArtistIds = await Storage.GetSavedArtistIdsAsync(ct).ConfigureAwait(true);
                if (ct.IsCancellationRequested || IsDisposed)
                {
                    return;
                }

                foreach (PixivArtistSummary artist in result.Artists)
                {
                    Artists.Add(new PixivArtistCardViewModel(
                        artist,
                        savedArtistIds.Contains(artist.Id),
                        ImageLoader,
                        _openArtist,
                        ToggleArtistSaveAsync));
                }

                NextUrl = result.NextUrl;
                CanLoadMore = !string.IsNullOrWhiteSpace(NextUrl);
                NotifyVisibilityProperties();
                RaiseFilterOptionsChanged();
            }
            else
            {
                PixivArtworkPageResult result = await ApiClient
                    .SearchArtworksAsync(trimmed, scope, SelectedAgeFilter, cancellationToken: ct)
                    .ConfigureAwait(true);

                IReadOnlySet<long> savedArtworkIds = await Storage.GetSavedArtworkIdsAsync(ct).ConfigureAwait(true);
                if (ct.IsCancellationRequested || IsDisposed)
                {
                    return;
                }

                int orderIndex = 0;
                foreach (PixivArtwork artwork in result.Artworks)
                {
                    _rawArtworks.Add(CreateArtworkCard(artwork, savedArtworkIds.Contains(artwork.Id), orderIndex++));
                }

                NextUrl = result.NextUrl;
                CanLoadMore = !string.IsNullOrWhiteSpace(NextUrl);
                ReprojectArtworks();
                RaiseFilterOptionsChanged();
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded.
        }
        catch (PixivApiException ex)
        {
            if (!ct.IsCancellationRequested && !IsDisposed)
            {
                RequiresAuth = ex.IsAuthenticationRequired;
                ErrorMessage = ex.IsAuthenticationRequired ? null : ex.Message;
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("PixivSearchViewModel.ExecuteSearchAsync", ex);
            if (!ct.IsCancellationRequested && !IsDisposed)
            {
                ErrorMessage = $"Search failed: {ex.Message}";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !IsDisposed)
            {
                IsLoading = false;
                NotifyVisibilityProperties();
            }
        }
    }

    [RelayCommand]
    public async Task LoadMoreAsync()
    {
        if (IsDisposed || IsLoading || IsLoadingMore || !CanLoadMore || string.IsNullOrWhiteSpace(NextUrl))
        {
            return;
        }

        IsLoadingMore = true;
        try
        {
            if (ActiveScope == PixivSearchScope.Artist)
            {
                PixivArtistSearchResult result = await ApiClient.SearchArtistsAsync(ActiveQuery, NextUrl).ConfigureAwait(true);
                IReadOnlySet<long> savedArtistIds = await Storage.GetSavedArtistIdsAsync().ConfigureAwait(true);
                var existing = Artists.Select(static a => a.ArtistId).ToHashSet();

                foreach (PixivArtistSummary artist in result.Artists)
                {
                    if (existing.Add(artist.Id))
                    {
                        Artists.Add(new PixivArtistCardViewModel(
                            artist,
                            savedArtistIds.Contains(artist.Id),
                            ImageLoader,
                            _openArtist,
                            ToggleArtistSaveAsync));
                    }
                }

                NextUrl = result.NextUrl;
                CanLoadMore = !string.IsNullOrWhiteSpace(NextUrl);
                NotifyVisibilityProperties();
            }
            else
            {
                PixivArtworkPageResult result = await ApiClient
                    .SearchArtworksAsync(ActiveQuery, ActiveScope, SelectedAgeFilter, NextUrl)
                    .ConfigureAwait(true);

                IReadOnlySet<long> savedArtworkIds = await Storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);
                var existing = _rawArtworks.Select(static a => a.ArtworkId).ToHashSet();
                int nextIndex = _rawArtworks.Count;
                bool directAppend = PixivBrowseCollectionHelper.CanTailAppendDirectly(ActiveToolbarFilter, ActiveSortField, ActiveSortDirection);

                foreach (PixivArtwork artwork in result.Artworks)
                {
                    if (existing.Add(artwork.Id))
                    {
                        PixivArtworkCardViewModel card = CreateArtworkCard(artwork, savedArtworkIds.Contains(artwork.Id), nextIndex++);
                        _rawArtworks.Add(card);
                        if (directAppend)
                        {
                            Artworks.Add(card);
                        }
                    }
                }

                NextUrl = result.NextUrl;
                CanLoadMore = !string.IsNullOrWhiteSpace(NextUrl);

                if (!directAppend)
                {
                    ReprojectArtworks();
                }
                else
                {
                    NotifyVisibilityProperties();
                }

                RaiseFilterOptionsChanged();
            }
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

    protected override IEnumerable<PixivArtworkCardViewModel> EnumerateAllRawArtworks() => _rawArtworks;

    protected override IReadOnlyList<PixivArtworkCardViewModel> GetFilterSourceArtworks() =>
        IsArtworkSearch ? _rawArtworks : [];

    protected override void OnToolbarProjectionChanged() => ReprojectArtworks();

    private void ReprojectArtworks()
    {
        ProjectArtworks(_rawArtworks, Artworks);
        NotifyVisibilityProperties();
    }

    protected override void NotifyVisibilityProperties()
    {
        OnPropertyChanged(nameof(HasArtworks));
        OnPropertyChanged(nameof(HasArtists));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowFilteredEmptyState));
        OnPropertyChanged(nameof(ShowGridSkeleton));
        OnPropertyChanged(nameof(ShowListSkeleton));
    }

    private async Task ToggleArtistSaveAsync(PixivArtistCardViewModel card)
    {
        try
        {
            if (card.IsSaved)
            {
                await Storage.RemoveSavedArtistAsync(card.ArtistId).ConfigureAwait(true);
                card.IsSaved = false;
            }
            else
            {
                await Storage.SaveArtistAsync(new PixivSavedArtistRecord(
                    card.Artist.Id,
                    card.Artist.Name,
                    card.Artist.Account,
                    card.Artist.AvatarUrl,
                    DateTimeOffset.UtcNow)).ConfigureAwait(true);
                card.IsSaved = true;
            }

            SyncBus.NotifySavedArtistsChanged();
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("PixivSearchViewModel.ToggleArtistSaveAsync", ex, $"ArtistId={card.ArtistId}");
        }
    }

    protected override void OnSavedArtworksChangedCore()
    {
        if (_rawArtworks.Count > 0)
        {
            Dispatcher.UIThread.Post(() => _ = SyncSavedArtworkStatesAsync());
        }
    }

    private void OnSavedArtistsChanged(object? sender, EventArgs e)
    {
        if (Artists.Count > 0)
        {
            Dispatcher.UIThread.Post(() => _ = SyncSavedArtistsAsync());
        }
    }

    private async Task SyncSavedArtistsAsync()
    {
        if (IsDisposed)
        {
            return;
        }

        try
        {
            IReadOnlySet<long> savedIds = await Storage.GetSavedArtistIdsAsync().ConfigureAwait(true);
            if (IsDisposed)
            {
                return;
            }

            foreach (PixivArtistCardViewModel card in Artists)
            {
                card.IsSaved = savedIds.Contains(card.ArtistId);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("PixivSearchViewModel.SyncSavedArtistsAsync", ex);
        }
    }

    protected override void DisposeCore()
    {
        SyncBus.SavedArtistsChanged -= OnSavedArtistsChanged;
    }
}
