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
/// Selectable chip representing either "All Saved Artists" or an individual app-local Saved Pixiv Artist.
/// </summary>
public sealed partial class PixivSavedArtistChipViewModel : ObservableObject
{
    private readonly PixivRemoteImageLoader? _imageLoader;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private Bitmap? _avatarBitmap;

    public PixivSavedArtistChipViewModel(
        bool isAllArtists,
        long artistId,
        string name,
        string account,
        string? avatarUrl,
        PixivRemoteImageLoader? imageLoader,
        IRelayCommand selectCommand,
        IRelayCommand? removeCommand = null,
        IRelayCommand? openProfileCommand = null)
    {
        IsAllArtists = isAllArtists;
        ArtistId = artistId;
        Name = name;
        Account = account;
        AvatarUrl = avatarUrl;
        _imageLoader = imageLoader;
        SelectCommand = selectCommand;
        RemoveCommand = removeCommand;
        OpenProfileCommand = openProfileCommand;

        if (!isAllArtists && !string.IsNullOrWhiteSpace(avatarUrl) && imageLoader is not null)
        {
            _ = LoadAvatarAsync(avatarUrl);
        }
    }

    public bool IsAllArtists { get; }
    public bool IsIndividualArtist => !IsAllArtists;
    public long ArtistId { get; }
    public string Name { get; }
    public string Account { get; }
    public string? AvatarUrl { get; }
    public bool HasAvatar => AvatarBitmap is not null;

    public IRelayCommand SelectCommand { get; }
    public IRelayCommand? RemoveCommand { get; }
    public IRelayCommand? OpenProfileCommand { get; }

    partial void OnAvatarBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasAvatar));

    private async Task LoadAvatarAsync(string url)
    {
        if (_imageLoader is null)
        {
            return;
        }

        Bitmap? bmp = await _imageLoader.LoadAsync(url).ConfigureAwait(false);
        if (bmp is not null)
        {
            Dispatcher.UIThread.Post(() => AvatarBitmap = bmp);
        }
    }
}

/// <summary>
/// ViewModel for Pixiv -> Saved (strictly app-local SQLite Saved Artworks &amp; Saved Artists, online browsing).
/// Supports toggling between Saved Artworks and Saved Artists with unified toolbar filter, sort, and view modes.
/// </summary>
public sealed partial class PixivSavedViewModel : PixivBrowseViewModelBase
{
    private const int MaxArtistFeedFanOutConcurrency = 3;

    private readonly Action<long, PixivArtistSummary?> _openArtistProfile;
    private readonly List<PixivArtworkCardViewModel> _rawSavedArtworks = [];
    private readonly List<PixivArtworkCardViewModel> _rawArtistFeedArtworks = [];

    [ObservableProperty]
    private bool _isShowingArtistsMode;

    [ObservableProperty]
    private long? _selectedArtistId;

    [ObservableProperty]
    private string _selectedArtistName = "All Saved Artists";

    public PixivSavedViewModel(
        IPixivStorageRepository storage,
        IPixivApiClient apiClient,
        IPixivAuthService authService,
        PixivRemoteImageLoader imageLoader,
        ThemeService themeService,
        PixivDataSyncBus syncBus,
        Action<PixivArtwork?, long> openArtwork,
        Action<PixivArtwork?, long> readArtwork,
        Action<long, PixivArtistSummary?> openArtistProfile,
        Action openPixivSettings,
        BrowseViewMode initialViewMode = BrowseViewMode.Large)
        : base(
            "Saved",
            "App-local saved Pixiv artworks and artists.",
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
        _openArtistProfile = openArtistProfile;
        SyncBus.SavedArtistsChanged += OnSavedArtistsChanged;
    }

    public ObservableCollection<PixivArtworkCardViewModel> SavedArtworks { get; } = [];
    public ObservableCollection<PixivSavedArtistChipViewModel> ArtistChips { get; } = [];
    public ObservableCollection<PixivArtworkCardViewModel> ArtistFeedArtworks { get; } = [];

    public bool IsShowingArtworksMode => !IsShowingArtistsMode;
    public bool HasSavedArtworks => SavedArtworks.Count > 0;
    public bool HasSavedArtists => ArtistChips.Count > 1;
    public bool HasArtistFeedArtworks => ArtistFeedArtworks.Count > 0;
    public bool IsIndividualArtistSelected => SelectedArtistId.HasValue;

    public bool ShowEmptySavedArtworks => IsShowingArtworksMode && !IsLoading && _rawSavedArtworks.Count == 0;
    public bool ShowFilteredEmptySavedArtworks => IsShowingArtworksMode && !IsLoading && _rawSavedArtworks.Count > 0 && !HasSavedArtworks && HasActiveToolbarFilter;
    public bool ShowEmptySavedArtists => IsShowingArtistsMode && !IsLoading && !HasSavedArtists;
    public bool ShowArtistFeedAuthPrompt => IsShowingArtistsMode && HasSavedArtists && RequiresAuth && !IsLoading;
    public bool ShowArtistFeedEmpty => IsShowingArtistsMode && HasSavedArtists && !RequiresAuth && !IsLoading && !HasError && _rawArtistFeedArtworks.Count == 0;
    public bool ShowFilteredEmptyArtistFeed => IsShowingArtistsMode && HasSavedArtists && !RequiresAuth && !IsLoading && !HasError && _rawArtistFeedArtworks.Count > 0 && !HasArtistFeedArtworks && HasActiveToolbarFilter;

    public bool ShowSavedGridSkeleton => IsShowingArtworksMode && IsLoading && !HasSavedArtworks && IsGridView;
    public bool ShowSavedListSkeleton => IsShowingArtworksMode && IsLoading && !HasSavedArtworks && IsListView;
    public bool ShowArtistFeedGridSkeleton => IsShowingArtistsMode && IsLoading && !HasArtistFeedArtworks && IsGridView;
    public bool ShowArtistFeedListSkeleton => IsShowingArtistsMode && IsLoading && !HasArtistFeedArtworks && IsListView;

    public string ItemCountLabel => IsShowingArtworksMode
        ? (HasActiveToolbarFilter
            ? $"{SavedArtworks.Count} of {_rawSavedArtworks.Count} saved artworks"
            : (SavedArtworks.Count == 1 ? "1 saved artwork" : $"{SavedArtworks.Count} saved artworks"))
        : (Math.Max(0, ArtistChips.Count - 1) == 1 ? "1 saved artist" : $"{Math.Max(0, ArtistChips.Count - 1)} saved artists");

    partial void OnIsShowingArtistsModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsShowingArtworksMode));
        OnPropertyChanged(nameof(ItemCountLabel));
        NotifyVisibilityProperties();
        _ = RefreshAsync();
    }

    partial void OnSelectedArtistIdChanged(long? value) => OnPropertyChanged(nameof(IsIndividualArtistSelected));

    public void OnActivated()
    {
        if (!HasActivated)
        {
            HasActivated = true;
            _ = RefreshAsync();
        }
    }

    [RelayCommand]
    private void ShowArtworks() => IsShowingArtistsMode = false;

    [RelayCommand]
    private void ShowArtists() => IsShowingArtistsMode = true;

    [RelayCommand]
    private void OpenSelectedArtistProfile()
    {
        if (SelectedArtistId is { } id)
        {
            PixivSavedArtistChipViewModel? chip = ArtistChips.FirstOrDefault(c => c.ArtistId == id);
            PixivArtistSummary? summary = chip is null
                ? null
                : new PixivArtistSummary(chip.ArtistId, chip.Name, chip.Account, chip.AvatarUrl);
            _openArtistProfile(id, summary);
        }
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (IsDisposed)
        {
            return;
        }

        CancellationTokenSource nextCts = ResetLoadCts();
        CancellationToken ct = nextCts.Token;

        IsLoading = true;
        ErrorMessage = null;
        RequiresAuth = false;
        CanLoadMore = false;
        NextUrl = null;

        try
        {
            if (IsShowingArtworksMode)
            {
                IReadOnlyList<PixivSavedArtworkRecord> records = await Storage.GetSavedArtworksAsync(ct).ConfigureAwait(true);
                if (ct.IsCancellationRequested || IsDisposed)
                {
                    return;
                }

                _rawSavedArtworks.Clear();
                int orderIndex = 0;
                foreach (PixivSavedArtworkRecord record in records)
                {
                    _rawSavedArtworks.Add(CreateArtworkCard(record, orderIndex++));
                }

                ReprojectActiveList();
                RaiseFilterOptionsChanged();
            }
            else
            {
                await LoadSavedArtistsAndFeedAsync(ct).ConfigureAwait(true);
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
            CrashLogger.LogException("PixivSavedViewModel.RefreshAsync", ex);
            if (!ct.IsCancellationRequested && !IsDisposed)
            {
                ErrorMessage = $"Could not load saved items: {ex.Message}";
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
    private async Task LoadMoreAsync()
    {
        if (IsDisposed || IsLoading || IsLoadingMore || !CanLoadMore || SelectedArtistId is not { } artistId || string.IsNullOrWhiteSpace(NextUrl))
        {
            return;
        }

        IsLoadingMore = true;
        try
        {
            PixivArtworkPageResult page = await ApiClient.GetArtistArtworksAsync(artistId, NextUrl).ConfigureAwait(true);
            IReadOnlySet<long> savedIds = await Storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);

            var existingIds = _rawArtistFeedArtworks.Select(static a => a.ArtworkId).ToHashSet();
            int nextIndex = _rawArtistFeedArtworks.Count;
            bool directAppend = PixivBrowseCollectionHelper.CanTailAppendDirectly(ActiveToolbarFilter, ActiveSortField, ActiveSortDirection);

            foreach (PixivArtwork artwork in page.Artworks)
            {
                if (existingIds.Add(artwork.Id))
                {
                    PixivArtworkCardViewModel card = CreateArtworkCard(artwork, savedIds.Contains(artwork.Id), nextIndex++);
                    _rawArtistFeedArtworks.Add(card);
                    if (directAppend)
                    {
                        ArtistFeedArtworks.Add(card);
                    }
                }
            }

            NextUrl = page.NextUrl;
            CanLoadMore = !string.IsNullOrWhiteSpace(NextUrl);
            if (!directAppend)
            {
                ReprojectActiveList();
            }
            else
            {
                OnPropertyChanged(nameof(HasArtistFeedArtworks));
            }

            RaiseFilterOptionsChanged();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsLoadingMore = false;
            NotifyVisibilityProperties();
        }
    }

    private async Task LoadSavedArtistsAndFeedAsync(CancellationToken ct)
    {
        IReadOnlyList<PixivSavedArtistRecord> artists = await Storage.GetSavedArtistsAsync(ct).ConfigureAwait(true);
        if (ct.IsCancellationRequested || IsDisposed)
        {
            return;
        }

        if (SelectedArtistId.HasValue && artists.All(a => a.ArtistId != SelectedArtistId.Value))
        {
            SelectedArtistId = null;
            SelectedArtistName = "All Saved Artists";
        }

        ArtistChips.Clear();
        ArtistChips.Add(new PixivSavedArtistChipViewModel(
            isAllArtists: true,
            artistId: 0,
            name: "All Saved Artists",
            account: string.Empty,
            avatarUrl: null,
            imageLoader: null,
            selectCommand: new RelayCommand(() => SelectArtistFilter(null, "All Saved Artists")))
        {
            IsSelected = !SelectedArtistId.HasValue
        });

        foreach (PixivSavedArtistRecord artist in artists)
        {
            long id = artist.ArtistId;
            string name = artist.Name;
            string account = artist.Account;
            string? avatar = artist.AvatarUrl;

            ArtistChips.Add(new PixivSavedArtistChipViewModel(
                isAllArtists: false,
                artistId: id,
                name: name,
                account: account,
                avatarUrl: avatar,
                imageLoader: ImageLoader,
                selectCommand: new RelayCommand(() => SelectArtistFilter(id, name)),
                removeCommand: new AsyncRelayCommand(() => RemoveSavedArtistAsync(id)),
                openProfileCommand: new RelayCommand(() => _openArtistProfile(id, new PixivArtistSummary(id, name, account, avatar))))
            {
                IsSelected = SelectedArtistId == id
            });
        }

        OnPropertyChanged(nameof(HasSavedArtists));
        OnPropertyChanged(nameof(ItemCountLabel));

        _rawArtistFeedArtworks.Clear();
        ArtistFeedArtworks.Clear();
        OnPropertyChanged(nameof(HasArtistFeedArtworks));

        if (artists.Count == 0)
        {
            RaiseFilterOptionsChanged();
            return;
        }

        if (!AuthService.HasRefreshToken)
        {
            RequiresAuth = true;
            RaiseFilterOptionsChanged();
            return;
        }

        IReadOnlySet<long> savedArtworkIds = await Storage.GetSavedArtworkIdsAsync(ct).ConfigureAwait(true);

        if (SelectedArtistId is { } targetId)
        {
            PixivArtworkPageResult page = await ApiClient.GetArtistArtworksAsync(targetId, cancellationToken: ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || IsDisposed)
            {
                return;
            }

            int orderIndex = 0;
            foreach (PixivArtwork artwork in page.Artworks)
            {
                _rawArtistFeedArtworks.Add(CreateArtworkCard(artwork, savedArtworkIds.Contains(artwork.Id), orderIndex++));
            }

            NextUrl = page.NextUrl;
            CanLoadMore = !string.IsNullOrWhiteSpace(NextUrl);
        }
        else
        {
            using var gate = new SemaphoreSlim(MaxArtistFeedFanOutConcurrency, MaxArtistFeedFanOutConcurrency);
            var combined = new List<PixivArtwork>();
            PixivApiException? authFailure = null;
            int failures = 0;

            Task[] tasks = artists.Select(artist => Task.Run(async () =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    PixivArtworkPageResult page = await ApiClient
                        .GetArtistArtworksAsync(artist.ArtistId, cancellationToken: ct)
                        .ConfigureAwait(false);

                    lock (combined)
                    {
                        combined.AddRange(page.Artworks);
                    }
                }
                catch (PixivApiException ex) when (ex.IsAuthenticationRequired)
                {
                    Interlocked.CompareExchange(ref authFailure, ex, null);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    Interlocked.Increment(ref failures);
                }
                finally
                {
                    gate.Release();
                }
            }, ct)).ToArray();

            await Task.WhenAll(tasks).ConfigureAwait(true);
            if (ct.IsCancellationRequested || IsDisposed)
            {
                return;
            }

            if (authFailure is not null && combined.Count == 0)
            {
                RequiresAuth = true;
                RaiseFilterOptionsChanged();
                return;
            }

            List<PixivArtwork> merged = combined
                .GroupBy(static a => a.Id)
                .Select(static g => g.First())
                .OrderByDescending(static a => a.CreatedAtUtc)
                .ThenByDescending(static a => a.Id)
                .ToList();

            int orderIndex = 0;
            foreach (PixivArtwork artwork in merged)
            {
                _rawArtistFeedArtworks.Add(CreateArtworkCard(artwork, savedArtworkIds.Contains(artwork.Id), orderIndex++));
            }

            if (merged.Count == 0 && failures > 0)
            {
                ErrorMessage = "Could not load online artworks from saved artists right now.";
            }
        }

        ReprojectActiveList();
        RaiseFilterOptionsChanged();
    }

    protected override IEnumerable<PixivArtworkCardViewModel> EnumerateAllRawArtworks()
    {
        foreach (PixivArtworkCardViewModel card in _rawSavedArtworks)
        {
            yield return card;
        }

        foreach (PixivArtworkCardViewModel card in _rawArtistFeedArtworks)
        {
            yield return card;
        }
    }

    protected override IReadOnlyList<PixivArtworkCardViewModel> GetFilterSourceArtworks() =>
        IsShowingArtworksMode ? _rawSavedArtworks : _rawArtistFeedArtworks;

    protected override void OnToolbarProjectionChanged() => ReprojectActiveList();

    private void ReprojectActiveList()
    {
        if (IsShowingArtworksMode)
        {
            ProjectArtworks(_rawSavedArtworks, SavedArtworks);
        }
        else
        {
            ProjectArtworks(_rawArtistFeedArtworks, ArtistFeedArtworks);
        }

        OnPropertyChanged(nameof(HasSavedArtworks));
        OnPropertyChanged(nameof(HasArtistFeedArtworks));
        OnPropertyChanged(nameof(ItemCountLabel));
        NotifyVisibilityProperties();
    }

    private void SelectArtistFilter(long? artistId, string name)
    {
        if (SelectedArtistId == artistId)
        {
            return;
        }

        SelectedArtistId = artistId;
        SelectedArtistName = name;
        foreach (PixivSavedArtistChipViewModel chip in ArtistChips)
        {
            chip.IsSelected = artistId.HasValue ? chip.ArtistId == artistId.Value : chip.IsAllArtists;
        }

        _ = RefreshAsync();
    }

    private async Task RemoveSavedArtistAsync(long artistId)
    {
        await Storage.RemoveSavedArtistAsync(artistId).ConfigureAwait(true);
        SyncBus.NotifySavedArtistsChanged();
    }

    protected override void NotifyVisibilityProperties()
    {
        OnPropertyChanged(nameof(ShowEmptySavedArtworks));
        OnPropertyChanged(nameof(ShowFilteredEmptySavedArtworks));
        OnPropertyChanged(nameof(ShowEmptySavedArtists));
        OnPropertyChanged(nameof(ShowArtistFeedAuthPrompt));
        OnPropertyChanged(nameof(ShowArtistFeedEmpty));
        OnPropertyChanged(nameof(ShowFilteredEmptyArtistFeed));
        OnPropertyChanged(nameof(ShowSavedGridSkeleton));
        OnPropertyChanged(nameof(ShowSavedListSkeleton));
        OnPropertyChanged(nameof(ShowArtistFeedGridSkeleton));
        OnPropertyChanged(nameof(ShowArtistFeedListSkeleton));
    }

    protected override void OnSavedArtworksChangedCore()
    {
        if (HasActivated)
        {
            Dispatcher.UIThread.Post(() => _ = SyncSavedArtworkBadgesOrReloadAsync());
        }
    }

    private async Task SyncSavedArtworkBadgesOrReloadAsync()
    {
        if (IsDisposed)
        {
            return;
        }

        if (IsShowingArtworksMode)
        {
            await RefreshAsync().ConfigureAwait(true);
        }
        else
        {
            await SyncSavedArtworkStatesAsync().ConfigureAwait(true);
        }
    }

    private void OnSavedArtistsChanged(object? sender, EventArgs e)
    {
        if (HasActivated && IsShowingArtistsMode)
        {
            Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        }
    }

    protected override void OnAuthStateChangedCore()
    {
        if (HasActivated && IsShowingArtistsMode)
        {
            Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        }
    }

    protected override void DisposeCore()
    {
        SyncBus.SavedArtistsChanged -= OnSavedArtistsChanged;
    }
}
