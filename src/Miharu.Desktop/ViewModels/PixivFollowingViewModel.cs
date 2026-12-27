using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Pixiv;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// ViewModel for Pixiv -> Following Artist (<c>/v2/illust/follow</c>) with pagination and graceful sign-in prompt.
/// </summary>
public sealed partial class PixivFollowingViewModel : SectionViewModelBase, IDisposable
{
    private readonly IPixivApiClient _apiClient;
    private readonly IPixivAuthService _authService;
    private readonly IPixivStorageRepository _storage;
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
    private bool _isLoading;

    [ObservableProperty]
    private bool _isLoadingMore;

    [ObservableProperty]
    private bool _requiresAuth;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _canLoadMore;

    public PixivFollowingViewModel(
        IPixivApiClient apiClient,
        IPixivAuthService authService,
        IPixivStorageRepository storage,
        PixivRemoteImageLoader imageLoader,
        ThemeService themeService,
        PixivDataSyncBus syncBus,
        Action<PixivArtwork?, long> openArtwork,
        Action openPixivSettings)
        : base(NavSection.PixivFollowing, "Following Artist", "Latest online artworks from artists you follow on Pixiv.")
    {
        _apiClient = apiClient;
        _authService = authService;
        _storage = storage;
        _imageLoader = imageLoader;
        _themeService = themeService;
        _syncBus = syncBus;
        _openArtwork = openArtwork;
        _openPixivSettings = openPixivSettings;

        _isGlassTransparencyEnabled = themeService.IsGlassTransparencyEnabled;
        _themeService.ThemeChanged += OnThemeChanged;
        _syncBus.SavedArtworksChanged += OnSavedArtworksChanged;
        _syncBus.AuthStateChanged += OnAuthStateChanged;
    }

    public ObservableCollection<PixivArtworkCardViewModel> Artworks { get; } = [];

    public bool HasArtworks => Artworks.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool ShowEmptyState => !IsLoading && !RequiresAuth && !HasError && !HasArtworks;
    public string CountLabel => Artworks.Count == 1 ? "1 artwork" : $"{Artworks.Count} artworks";

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyState));
    partial void OnRequiresAuthChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyState));
    partial void OnErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    public void OnActivated()
    {
        if (!_hasActivated)
        {
            _hasActivated = true;
            _ = RefreshAsync();
        }
    }

    [RelayCommand]
    private void OpenPixivSettings() => _openPixivSettings();

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prev = Interlocked.Exchange(ref _loadCts, nextCts);
        prev?.Cancel();
        prev?.Dispose();
        CancellationToken ct = nextCts.Token;

        IsLoading = true;
        ErrorMessage = null;
        RequiresAuth = false;
        _nextUrl = null;
        CanLoadMore = false;

        if (!_authService.HasRefreshToken)
        {
            Artworks.Clear();
            OnPropertyChanged(nameof(HasArtworks));
            OnPropertyChanged(nameof(CountLabel));
            RequiresAuth = true;
            IsLoading = false;
            return;
        }

        try
        {
            PixivArtworkPageResult page = await _apiClient.GetFollowingArtworksAsync(cancellationToken: ct).ConfigureAwait(true);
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
            OnPropertyChanged(nameof(CountLabel));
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
            CrashLogger.LogException("PixivFollowingViewModel.RefreshAsync", ex);
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Could not load following feed: {ex.Message}";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(ShowEmptyState));
            }
        }
    }

    [RelayCommand]
    public async Task LoadMoreAsync()
    {
        if (_disposed || IsLoading || IsLoadingMore || !CanLoadMore || string.IsNullOrWhiteSpace(_nextUrl))
        {
            return;
        }

        IsLoadingMore = true;
        try
        {
            PixivArtworkPageResult page = await _apiClient.GetFollowingArtworksAsync(_nextUrl).ConfigureAwait(true);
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
            OnPropertyChanged(nameof(CountLabel));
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
        if (_hasActivated)
        {
            Dispatcher.UIThread.Post(() => _ = RefreshAsync());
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
        _syncBus.SavedArtworksChanged -= OnSavedArtworksChanged;
        _syncBus.AuthStateChanged -= OnAuthStateChanged;

        CancellationTokenSource? cts = Interlocked.Exchange(ref _loadCts, null);
        cts?.Cancel();
        cts?.Dispose();
    }
}
