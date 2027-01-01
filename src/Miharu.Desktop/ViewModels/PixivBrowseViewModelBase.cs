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
/// Shared Native AOT-safe base class for all 5 Pixiv browse ViewModels (<c>Saved</c>, <c>Following</c>,
/// <c>Favorite Tag</c>, <c>Browse/Rankings</c>, and <c>Search</c>). Centralizes toolbar projection,
/// view-mode state, save/unsave state sync, download-state sync, auth/theme event subscriptions,
/// load cancellation, and deterministic disposal.
/// </summary>
public abstract partial class PixivBrowseViewModelBase : SectionViewModelBase, IPixivBrowseToolbarTarget, IDisposable
{
    private CancellationTokenSource? _loadCts;
    private int _disposed;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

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

    protected PixivBrowseViewModelBase(
        string title,
        string subtitle,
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
        : base(NavSection.Pixiv, title, subtitle)
    {
        ApiClient = apiClient;
        AuthService = authService;
        Storage = storage;
        ImageLoader = imageLoader;
        ThemeService = themeService;
        SyncBus = syncBus;
        OpenArtworkAction = openArtwork;
        ReadArtworkAction = readArtwork;
        OpenPixivSettingsAction = openPixivSettings;
        _currentViewMode = initialViewMode;

        _isGlassTransparencyEnabled = themeService.IsGlassTransparencyEnabled;
        ThemeService.ThemeChanged += OnThemeChanged;
        SyncBus.SavedArtworksChanged += OnSavedArtworksChanged;
        SyncBus.AuthStateChanged += OnAuthStateChanged;
        SyncBus.DownloadStatesChanged += OnDownloadStatesChanged;
    }

    public event EventHandler? FilterOptionsChanged;

    protected IPixivApiClient ApiClient { get; }
    protected IPixivAuthService AuthService { get; }
    protected IPixivStorageRepository Storage { get; }
    protected PixivRemoteImageLoader ImageLoader { get; }
    protected ThemeService ThemeService { get; }
    protected PixivDataSyncBus SyncBus { get; }
    protected Action<PixivArtwork?, long> OpenArtworkAction { get; }
    protected Action<PixivArtwork?, long> ReadArtworkAction { get; }
    protected Action OpenPixivSettingsAction { get; }

    protected string? NextUrl { get; set; }
    protected bool HasActivated { get; set; }
    protected bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasActiveToolbarFilter => ActiveToolbarFilter.HasActiveFilters;

    public IReadOnlyList<int> GridSkeletonItems => BrowseViewMetrics.GridSkeletonItems;
    public IReadOnlyList<int> ListSkeletonItems => BrowseViewMetrics.ListSkeletonItems;

    public bool IsGridView => CurrentViewMode != BrowseViewMode.List;
    public bool IsListView => CurrentViewMode == BrowseViewMode.List;
    public bool IsSmallView => CurrentViewMode == BrowseViewMode.Small;
    public double GridMinItemWidth => BrowseViewMetrics.GetGridMinItemWidth(CurrentViewMode);
    public double GridMaxItemWidth => BrowseViewMetrics.GetGridMaxItemWidth(CurrentViewMode);
    public double GridSpacing => BrowseViewMetrics.GetGridSpacing(CurrentViewMode);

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
        foreach (PixivArtworkCardViewModel card in EnumerateAllRawArtworks())
        {
            card.IsSmallView = small;
        }

        OnPropertyChanged(nameof(IsGridView));
        OnPropertyChanged(nameof(IsListView));
        OnPropertyChanged(nameof(IsSmallView));
        OnPropertyChanged(nameof(GridMinItemWidth));
        OnPropertyChanged(nameof(GridMaxItemWidth));
        OnPropertyChanged(nameof(GridSpacing));
        OnCurrentViewModeUpdated(value);
        NotifyVisibilityProperties();
    }

    public IReadOnlyList<string> GetFilterAuthorOptions()
    {
        IReadOnlyList<PixivArtworkCardViewModel> source = GetFilterSourceArtworks();
        return source.Count == 0 ? [] : PixivBrowseCollectionHelper.ExtractAuthorOptions(source);
    }

    public IReadOnlyList<string> GetFilterTagOptions()
    {
        IReadOnlyList<PixivArtworkCardViewModel> source = GetFilterSourceArtworks();
        return source.Count == 0 ? [] : PixivBrowseCollectionHelper.ExtractTagOptions(source);
    }

    public void ApplyToolbarFilter(PixivFilterCriteria criteria)
    {
        ActiveToolbarFilter = criteria ?? PixivFilterCriteria.Empty;
        OnPropertyChanged(nameof(HasActiveToolbarFilter));
        OnToolbarProjectionChanged();
    }

    [RelayCommand]
    public void ResetToolbarFilter()
    {
        if (ActiveToolbarFilter.HasActiveFilters)
        {
            ActiveToolbarFilter = PixivFilterCriteria.Empty;
            OnPropertyChanged(nameof(HasActiveToolbarFilter));
            OnToolbarProjectionChanged();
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
        OnToolbarProjectionChanged();
    }

    public void SetViewMode(BrowseViewMode mode)
    {
        if (CurrentViewMode != mode)
        {
            CurrentViewMode = mode;
        }
    }

    [RelayCommand]
    protected void OpenPixivSettings() => OpenPixivSettingsAction();

    protected CancellationToken ResetLoadCts()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return new CancellationToken(canceled: true);
        }

        CancellationTokenSource nextCts = new();
        CancellationToken ct = nextCts.Token;
        CancellationTokenSource? prev = Interlocked.Exchange(ref _loadCts, nextCts);
        prev?.Cancel();
        prev?.Dispose();

        if (Volatile.Read(ref _disposed) != 0 &&
            ReferenceEquals(Interlocked.CompareExchange(ref _loadCts, null, nextCts), nextCts))
        {
            nextCts.Cancel();
            nextCts.Dispose();
            return new CancellationToken(canceled: true);
        }

        return ct;
    }

    protected PixivArtworkCardViewModel CreateArtworkCard(
        PixivArtwork artwork,
        bool isSaved,
        int originalOrderIndex,
        int? rankPosition = null) =>
        new(
            artwork,
            isSaved,
            ImageLoader,
            OpenArtworkAction,
            ToggleArtworkSaveAsync,
            rankPosition: rankPosition,
            readArtwork: ReadArtworkAction,
            originalOrderIndex: originalOrderIndex,
            isSmallView: IsSmallView,
            downloadBridge: SyncBus.DownloadBridge);

    protected PixivArtworkCardViewModel CreateArtworkCard(
        PixivSavedArtworkRecord record,
        int originalOrderIndex) =>
        new(
            record,
            ImageLoader,
            OpenArtworkAction,
            ToggleArtworkSaveAsync,
            readArtwork: ReadArtworkAction,
            originalOrderIndex: originalOrderIndex,
            isSmallView: IsSmallView,
            downloadBridge: SyncBus.DownloadBridge);

    protected void ProjectArtworks(
        IReadOnlyList<PixivArtworkCardViewModel> source,
        ObservableCollection<PixivArtworkCardViewModel> target) =>
        PixivBrowseCollectionHelper.Project(
            source,
            target,
            ActiveToolbarFilter,
            ActiveSortField,
            ActiveSortDirection,
            IsSmallView);

    protected void RaiseFilterOptionsChanged() => FilterOptionsChanged?.Invoke(this, EventArgs.Empty);

    protected async Task ToggleArtworkSaveAsync(PixivArtworkCardViewModel card)
    {
        try
        {
            if (card.IsSaved)
            {
                await Storage.RemoveSavedArtworkAsync(card.ArtworkId).ConfigureAwait(true);
                card.IsSaved = false;
            }
            else
            {
                await Storage.SaveArtworkAsync(card.ToSavedRecord()).ConfigureAwait(true);
                card.IsSaved = true;
            }

            SyncBus.NotifySavedArtworksChanged();
        }
        catch (Exception ex)
        {
            CrashLogger.LogException($"{GetType().Name}.ToggleArtworkSaveAsync", ex, $"ArtworkId={card.ArtworkId}");
        }
    }

    protected async Task SyncSavedArtworkStatesAsync()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        try
        {
            IReadOnlySet<long> savedIds = await Storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            foreach (PixivArtworkCardViewModel card in EnumerateAllRawArtworks())
            {
                card.IsSaved = savedIds.Contains(card.ArtworkId);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException($"{GetType().Name}.SyncSavedArtworkStatesAsync", ex);
        }
    }

    protected abstract IEnumerable<PixivArtworkCardViewModel> EnumerateAllRawArtworks();
    protected abstract IReadOnlyList<PixivArtworkCardViewModel> GetFilterSourceArtworks();
    protected abstract void OnToolbarProjectionChanged();
    protected abstract void NotifyVisibilityProperties();

    protected virtual void OnCurrentViewModeUpdated(BrowseViewMode value) { }

    protected virtual void OnSavedArtworksChangedCore()
    {
        if (HasActivated)
        {
            Dispatcher.UIThread.Post(() => _ = SyncSavedArtworkStatesAsync());
        }
    }

    protected virtual void OnAuthStateChangedCore() { }

    protected virtual void DisposeCore() { }

    private void OnDownloadStatesChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (Volatile.Read(ref _disposed) != 0 || SyncBus.DownloadBridge is not { } bridge)
            {
                return;
            }

            foreach (PixivArtworkCardViewModel card in EnumerateAllRawArtworks())
            {
                card.DownloadStatus = bridge.GetArtworkDownloadStatus(card.ArtworkId);
            }
        });
    }

    private void OnSavedArtworksChanged(object? sender, EventArgs e) => OnSavedArtworksChangedCore();

    private void OnAuthStateChanged(object? sender, EventArgs e) => OnAuthStateChangedCore();

    private void OnThemeChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => IsGlassTransparencyEnabled = ThemeService.IsGlassTransparencyEnabled);

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposing || Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        ThemeService.ThemeChanged -= OnThemeChanged;
        SyncBus.SavedArtworksChanged -= OnSavedArtworksChanged;
        SyncBus.AuthStateChanged -= OnAuthStateChanged;
        SyncBus.DownloadStatesChanged -= OnDownloadStatesChanged;
        DisposeCore();

        CancellationTokenSource? cts = Interlocked.Exchange(ref _loadCts, null);
        cts?.Cancel();
        cts?.Dispose();
    }
}
