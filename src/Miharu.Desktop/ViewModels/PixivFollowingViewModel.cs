using System.Collections.ObjectModel;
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
/// ViewModel for Pixiv -> Following Artist (<c>/v2/illust/follow</c>) with pagination,
/// dynamic client-side filter/sort, view modes, and graceful sign-in prompt.
/// </summary>
public sealed partial class PixivFollowingViewModel : PixivBrowseViewModelBase
{
    private readonly List<PixivArtworkCardViewModel> _rawArtworks = [];

    [ObservableProperty]
    private PixivAgeFilter? _selectedAgeFilter;

    public PixivFollowingViewModel(
        IPixivApiClient apiClient,
        IPixivAuthService authService,
        IPixivStorageRepository storage,
        PixivRemoteImageLoader imageLoader,
        ThemeService themeService,
        PixivDataSyncBus syncBus,
        Action<PixivArtwork?, long> openArtwork,
        Action<PixivArtwork?, long> readArtwork,
        Action openPixivSettings,
        BrowseViewMode initialViewMode = BrowseViewMode.Large)
        : base(
            "Following Artist",
            "Latest online artworks from artists you follow on Pixiv.",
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
    }

    public event EventHandler? ToolbarFiltersChanged;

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

    partial void OnSelectedAgeFilterChanged(PixivAgeFilter? value)
    {
        OnPropertyChanged(nameof(SelectedRatingLabel));
        ToolbarFiltersChanged?.Invoke(this, EventArgs.Empty);
        ReprojectArtworks();
    }

    public bool HasArtworks => Artworks.Count > 0;
    public bool ShowFilteredEmptyState => !IsLoading && !RequiresAuth && !HasError && _rawArtworks.Count > 0 && !HasArtworks && HasActiveToolbarFilter;
    public bool ShowEmptyState => !IsLoading && !RequiresAuth && !HasError && _rawArtworks.Count == 0;
    public string CountLabel => HasActiveToolbarFilter
        ? $"{Artworks.Count} of {_rawArtworks.Count} artworks"
        : (Artworks.Count == 1 ? "1 artwork" : $"{Artworks.Count} artworks");

    public bool ShowGridSkeleton => IsLoading && !HasArtworks && IsGridView;
    public bool ShowListSkeleton => IsLoading && !HasArtworks && IsListView;

    public void OnActivated()
    {
        if (!HasActivated)
        {
            HasActivated = true;
            _ = RefreshAsync();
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
        NextUrl = null;
        CanLoadMore = false;

        if (!AuthService.HasRefreshToken)
        {
            _rawArtworks.Clear();
            Artworks.Clear();
            NotifyVisibilityProperties();
            RaiseFilterOptionsChanged();
            RequiresAuth = true;
            IsLoading = false;
            return;
        }

        try
        {
            PixivArtworkPageResult page = await ApiClient.GetFollowingArtworksAsync(cancellationToken: ct).ConfigureAwait(true);
            IReadOnlySet<long> savedIds = await Storage.GetSavedArtworkIdsAsync(ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || IsDisposed)
            {
                return;
            }

            _rawArtworks.Clear();
            int orderIndex = 0;
            foreach (PixivArtwork artwork in page.Artworks)
            {
                _rawArtworks.Add(CreateArtworkCard(artwork, savedIds.Contains(artwork.Id), orderIndex++));
            }

            NextUrl = page.NextUrl;
            CanLoadMore = !string.IsNullOrWhiteSpace(NextUrl);
            ReprojectArtworks();
            RaiseFilterOptionsChanged();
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
            CrashLogger.LogException("PixivFollowingViewModel.RefreshAsync", ex);
            if (!ct.IsCancellationRequested && !IsDisposed)
            {
                ErrorMessage = $"Could not load following feed: {ex.Message}";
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
            PixivArtworkPageResult page = await ApiClient.GetFollowingArtworksAsync(NextUrl).ConfigureAwait(true);
            IReadOnlySet<long> savedIds = await Storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);
            var existingIds = _rawArtworks.Select(static a => a.ArtworkId).ToHashSet();
            int nextIndex = _rawArtworks.Count;
            bool directAppend = SelectedAgeFilter is null &&
                                PixivBrowseCollectionHelper.CanTailAppendDirectly(ActiveToolbarFilter, ActiveSortField, ActiveSortDirection);

            foreach (PixivArtwork artwork in page.Artworks)
            {
                if (existingIds.Add(artwork.Id))
                {
                    PixivArtworkCardViewModel card = CreateArtworkCard(artwork, savedIds.Contains(artwork.Id), nextIndex++);
                    _rawArtworks.Add(card);
                    if (directAppend)
                    {
                        Artworks.Add(card);
                    }
                }
            }

            NextUrl = page.NextUrl;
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

    protected override IReadOnlyList<PixivArtworkCardViewModel> GetFilterSourceArtworks() => _rawArtworks;

    protected override void OnToolbarProjectionChanged() => ReprojectArtworks();

    private void ReprojectArtworks()
    {
        IReadOnlyList<PixivArtworkCardViewModel> ageFiltered = SelectedAgeFilter == PixivAgeFilter.R18
            ? _rawArtworks.Where(static c => c.IsR18).ToList()
            : _rawArtworks;

        ProjectArtworks(ageFiltered, Artworks);
        NotifyVisibilityProperties();
    }

    protected override void NotifyVisibilityProperties()
    {
        OnPropertyChanged(nameof(HasArtworks));
        OnPropertyChanged(nameof(CountLabel));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowFilteredEmptyState));
        OnPropertyChanged(nameof(ShowGridSkeleton));
        OnPropertyChanged(nameof(ShowListSkeleton));
    }

    protected override void OnAuthStateChangedCore()
    {
        if (HasActivated)
        {
            Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        }
    }
}
