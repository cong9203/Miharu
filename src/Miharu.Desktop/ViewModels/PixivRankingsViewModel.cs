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
/// ViewModel for Pixiv -> Browse supporting <c>Recommended</c> (<c>/v1/illust/recommended</c>, default)
/// and Rankings (<c>Daily</c> / <c>Weekly</c> / <c>Monthly</c>) with age-rating filtering,
/// dynamic client-side filter/sort, and Large/Small/List view modes.
/// </summary>
public sealed partial class PixivRankingsViewModel : PixivBrowseViewModelBase
{
    public static readonly IReadOnlyList<string> FeedOptions = ["Recommended", "Daily", "Weekly", "Monthly"];
    public static readonly IReadOnlyList<string> RecommendedRatingOptions = ["All", "R-18"];
    public static readonly IReadOnlyList<string> RankingRatingOptions = ["All-age", "R-18"];
    private const int MaxRecommendedR18AutoAdvancePages = 2;

    private readonly List<PixivArtworkCardViewModel> _rawArtworks = [];
    private bool _suppressAutoRefresh;

    [ObservableProperty]
    private PixivBrowseFeed _selectedFeed = PixivBrowseFeed.Recommended;

    [ObservableProperty]
    private PixivAgeFilter? _selectedRecommendedAgeFilter;

    [ObservableProperty]
    private PixivAgeFilter _selectedAgeFilter = PixivAgeFilter.AllAge;

    [ObservableProperty]
    private PixivRankingPeriod _selectedPeriod = PixivRankingPeriod.Daily;

    public PixivRankingsViewModel(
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
            "Browse",
            "Browse recommended Pixiv artworks and rankings.",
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

    public bool IsRecommendedFeedSelected => SelectedFeed == PixivBrowseFeed.Recommended;
    public bool IsRankingFeedSelected => SelectedFeed != PixivBrowseFeed.Recommended;
    public IReadOnlyList<string> BrowseFeedOptions => FeedOptions;
    public IReadOnlyList<string> BrowseRatingOptions => IsRecommendedFeedSelected ? RecommendedRatingOptions : RankingRatingOptions;

    public string SelectedFeedLabel => SelectedFeed switch
    {
        PixivBrowseFeed.Daily => "Daily",
        PixivBrowseFeed.Weekly => "Weekly",
        PixivBrowseFeed.Monthly => "Monthly",
        _ => "Recommended"
    };

    public string SelectedRatingLabel => IsRecommendedFeedSelected
        ? (SelectedRecommendedAgeFilter == PixivAgeFilter.R18 ? "R-18" : "All")
        : (SelectedAgeFilter == PixivAgeFilter.R18 ? "R-18" : "All-age");

    public bool IsAllAgeSelected => SelectedAgeFilter == PixivAgeFilter.AllAge;
    public bool IsR18Selected => SelectedAgeFilter == PixivAgeFilter.R18;

    public bool IsDailySelected => SelectedPeriod == PixivRankingPeriod.Daily;
    public bool IsWeeklySelected => SelectedPeriod == PixivRankingPeriod.Weekly;
    public bool IsMonthlySelected => SelectedPeriod == PixivRankingPeriod.Monthly;
    public bool IsMonthlyEnabled => PixivRankingModeMapper.IsSupported(SelectedAgeFilter, PixivRankingPeriod.Monthly);
    public string MonthlyTooltip => IsMonthlyEnabled
        ? "Monthly rankings"
        : "Pixiv only provides Daily and Weekly rankings for R-18";

    public string EmptyStateTitle => IsRecommendedFeedSelected ? "No recommended artworks" : "No ranking entries";
    public string EmptyStateMessage => IsRecommendedFeedSelected
        ? (SelectedRecommendedAgeFilter == PixivAgeFilter.R18
            ? "No R-18 artworks were found in the fetched recommendation pages. Try Load More or switch to All."
            : "Try refreshing to load more recommendations.")
        : "Try switching feed or refreshing rankings.";

    public bool HasArtworks => Artworks.Count > 0;
    public bool ShowFilteredEmptyState => !IsLoading && !RequiresAuth && !HasError && _rawArtworks.Count > 0 && !HasArtworks && HasActiveToolbarFilter;
    public bool ShowEmptyState => !IsLoading && !RequiresAuth && !HasError && _rawArtworks.Count == 0;

    public bool ShowGridSkeleton => IsLoading && !HasArtworks && IsGridView;
    public bool ShowListSkeleton => IsLoading && !HasArtworks && IsListView;

    partial void OnSelectedFeedChanged(PixivBrowseFeed value)
    {
        if (value is PixivBrowseFeed.Daily or PixivBrowseFeed.Weekly or PixivBrowseFeed.Monthly)
        {
            PixivRankingPeriod desiredPeriod = value switch
            {
                PixivBrowseFeed.Weekly => PixivRankingPeriod.Weekly,
                PixivBrowseFeed.Monthly => PixivRankingPeriod.Monthly,
                _ => PixivRankingPeriod.Daily
            };

            PixivRankingPeriod effectivePeriod = PixivRankingModeMapper.GetEffectivePeriod(SelectedAgeFilter, desiredPeriod);
            _suppressAutoRefresh = true;
            try
            {
                SelectedPeriod = effectivePeriod;
                if (effectivePeriod != desiredPeriod)
                {
                    SelectedFeed = effectivePeriod switch
                    {
                        PixivRankingPeriod.Weekly => PixivBrowseFeed.Weekly,
                        PixivRankingPeriod.Monthly => PixivBrowseFeed.Monthly,
                        _ => PixivBrowseFeed.Daily
                    };
                }
            }
            finally
            {
                _suppressAutoRefresh = false;
            }
        }

        OnPropertyChanged(nameof(IsRecommendedFeedSelected));
        OnPropertyChanged(nameof(IsRankingFeedSelected));
        OnPropertyChanged(nameof(BrowseRatingOptions));
        OnPropertyChanged(nameof(SelectedFeedLabel));
        OnPropertyChanged(nameof(SelectedRatingLabel));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateMessage));
        ToolbarFiltersChanged?.Invoke(this, EventArgs.Empty);

        if (HasActivated && !_suppressAutoRefresh)
        {
            _ = RefreshAsync();
        }
    }

    partial void OnSelectedRecommendedAgeFilterChanged(PixivAgeFilter? value)
    {
        OnPropertyChanged(nameof(SelectedRatingLabel));
        OnPropertyChanged(nameof(EmptyStateMessage));
        ToolbarFiltersChanged?.Invoke(this, EventArgs.Empty);

        if (HasActivated && !_suppressAutoRefresh && IsRecommendedFeedSelected)
        {
            _ = RefreshAsync();
        }
    }

    partial void OnSelectedAgeFilterChanged(PixivAgeFilter value)
    {
        if (!PixivRankingModeMapper.IsSupported(value, SelectedPeriod))
        {
            PixivRankingPeriod stepped = PixivRankingModeMapper.GetEffectivePeriod(value, SelectedPeriod);
            _suppressAutoRefresh = true;
            try
            {
                SelectedPeriod = stepped;
                if (IsRankingFeedSelected)
                {
                    SelectedFeed = stepped switch
                    {
                        PixivRankingPeriod.Weekly => PixivBrowseFeed.Weekly,
                        PixivRankingPeriod.Monthly => PixivBrowseFeed.Monthly,
                        _ => PixivBrowseFeed.Daily
                    };
                }
            }
            finally
            {
                _suppressAutoRefresh = false;
            }
        }

        OnPropertyChanged(nameof(IsAllAgeSelected));
        OnPropertyChanged(nameof(IsR18Selected));
        OnPropertyChanged(nameof(IsMonthlyEnabled));
        OnPropertyChanged(nameof(MonthlyTooltip));
        OnPropertyChanged(nameof(SelectedFeedLabel));
        OnPropertyChanged(nameof(SelectedRatingLabel));
        ToolbarFiltersChanged?.Invoke(this, EventArgs.Empty);

        if (HasActivated && !_suppressAutoRefresh && IsRankingFeedSelected)
        {
            _ = RefreshAsync();
        }
    }

    partial void OnSelectedPeriodChanged(PixivRankingPeriod value)
    {
        OnPropertyChanged(nameof(IsDailySelected));
        OnPropertyChanged(nameof(IsWeeklySelected));
        OnPropertyChanged(nameof(IsMonthlySelected));

        if (HasActivated && !_suppressAutoRefresh && IsRankingFeedSelected)
        {
            _ = RefreshAsync();
        }
    }

    public void OnActivated()
    {
        if (!HasActivated)
        {
            HasActivated = true;
            _ = RefreshAsync();
        }
    }

    public void SetFeedFromLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return;
        }

        PixivBrowseFeed nextFeed = label switch
        {
            "Daily" => PixivBrowseFeed.Daily,
            "Weekly" => PixivBrowseFeed.Weekly,
            "Monthly" => PixivBrowseFeed.Monthly,
            _ => PixivBrowseFeed.Recommended
        };

        if (SelectedFeed != nextFeed)
        {
            SelectedFeed = nextFeed;
        }
    }

    public void SetRatingFromLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return;
        }

        bool isR18 = string.Equals(label, "R-18", StringComparison.OrdinalIgnoreCase);
        if (IsRecommendedFeedSelected)
        {
            PixivAgeFilter? nextFilter = isR18 ? PixivAgeFilter.R18 : null;
            if (SelectedRecommendedAgeFilter != nextFilter)
            {
                SelectedRecommendedAgeFilter = nextFilter;
            }
        }
        else
        {
            PixivAgeFilter nextFilter = isR18 ? PixivAgeFilter.R18 : PixivAgeFilter.AllAge;
            if (SelectedAgeFilter != nextFilter)
            {
                SelectedAgeFilter = nextFilter;
            }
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
            bool isRecommended = SelectedFeed == PixivBrowseFeed.Recommended;
            List<PixivArtwork> collectedArtworks = [];
            string? nextUrl;

            if (isRecommended)
            {
                PixivAgeFilter? recFilter = SelectedRecommendedAgeFilter;
                PixivArtworkPageResult page = await ApiClient
                    .GetRecommendedArtworksAsync(recFilter, cancellationToken: ct)
                    .ConfigureAwait(true);

                collectedArtworks.AddRange(page.Artworks);
                nextUrl = page.NextUrl;

                // When R-18 client-side filtering yields 0 hits on page 1, auto-advance up to 2 pages.
                int extraPages = 0;
                while (recFilter == PixivAgeFilter.R18 &&
                       collectedArtworks.Count == 0 &&
                       !string.IsNullOrWhiteSpace(nextUrl) &&
                       extraPages < MaxRecommendedR18AutoAdvancePages &&
                       !ct.IsCancellationRequested)
                {
                    extraPages++;
                    PixivArtworkPageResult more = await ApiClient
                        .GetRecommendedArtworksAsync(recFilter, nextUrl, ct)
                        .ConfigureAwait(true);
                    collectedArtworks.AddRange(more.Artworks);
                    nextUrl = more.NextUrl;
                }
            }
            else
            {
                PixivArtworkPageResult page = await ApiClient
                    .GetRankingsAsync(SelectedAgeFilter, SelectedPeriod, cancellationToken: ct)
                    .ConfigureAwait(true);
                collectedArtworks.AddRange(page.Artworks);
                nextUrl = page.NextUrl;
            }

            IReadOnlySet<long> savedIds = await Storage.GetSavedArtworkIdsAsync(ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || IsDisposed)
            {
                return;
            }

            _rawArtworks.Clear();
            int rank = 1;
            int orderIndex = 0;
            foreach (PixivArtwork artwork in collectedArtworks)
            {
                _rawArtworks.Add(CreateArtworkCard(
                    artwork,
                    savedIds.Contains(artwork.Id),
                    orderIndex++,
                    rankPosition: isRecommended ? null : rank++));
            }

            NextUrl = nextUrl;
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
            CrashLogger.LogException("PixivRankingsViewModel.RefreshAsync", ex);
            if (!ct.IsCancellationRequested && !IsDisposed)
            {
                ErrorMessage = $"Could not load rankings: {ex.Message}";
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
            bool isRecommended = SelectedFeed == PixivBrowseFeed.Recommended;
            PixivArtworkPageResult page = isRecommended
                ? await ApiClient.GetRecommendedArtworksAsync(SelectedRecommendedAgeFilter, NextUrl).ConfigureAwait(true)
                : await ApiClient.GetRankingsAsync(SelectedAgeFilter, SelectedPeriod, NextUrl).ConfigureAwait(true);

            IReadOnlySet<long> savedIds = await Storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);
            var existingIds = _rawArtworks.Select(static a => a.ArtworkId).ToHashSet();
            int rank = _rawArtworks.Count + 1;
            int orderIndex = _rawArtworks.Count;
            bool directAppend = PixivBrowseCollectionHelper.CanTailAppendDirectly(ActiveToolbarFilter, ActiveSortField, ActiveSortDirection);

            foreach (PixivArtwork artwork in page.Artworks)
            {
                if (existingIds.Add(artwork.Id))
                {
                    PixivArtworkCardViewModel card = CreateArtworkCard(
                        artwork,
                        savedIds.Contains(artwork.Id),
                        orderIndex++,
                        rankPosition: isRecommended ? null : rank++);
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
        ProjectArtworks(_rawArtworks, Artworks);
        NotifyVisibilityProperties();
    }

    protected override void NotifyVisibilityProperties()
    {
        OnPropertyChanged(nameof(HasArtworks));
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
