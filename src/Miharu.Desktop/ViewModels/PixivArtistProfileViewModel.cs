using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Pixiv;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Pixiv;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// ViewModel for Pixiv Artist Profile: displays artist header, Save Artist toggle, and paginated online artworks.
/// </summary>
public sealed partial class PixivArtistProfileViewModel : ObservableObject, IDisposable
{
    private readonly long _artistId;
    private readonly IPixivApiClient _apiClient;
    private readonly IPixivStorageRepository _storage;
    private readonly PixivRemoteImageLoader _imageLoader;
    private readonly PixivDataSyncBus _syncBus;
    private readonly Action _navigateBack;
    private readonly Action<PixivArtwork?, long> _openArtwork;
    private readonly Action<PixivArtwork?, long> _readArtwork;
    private readonly Action _openPixivSettings;

    private CancellationTokenSource? _loadCts;
    private string? _nextUrl;
    private bool _disposed;

    [ObservableProperty]
    private PixivArtistProfile? _profile;

    [ObservableProperty]
    private string _artistName;

    [ObservableProperty]
    private string _artistAccount;

    [ObservableProperty]
    private string? _artistAvatarUrl;

    [ObservableProperty]
    private Bitmap? _avatarBitmap;

    [ObservableProperty]
    private bool _isArtistSaved;

    [ObservableProperty]
    private bool _isLoading = true;

    [ObservableProperty]
    private bool _isLoadingMore;

    [ObservableProperty]
    private bool _requiresAuth;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _canLoadMore;

    public PixivArtistProfileViewModel(
        long artistId,
        PixivArtistSummary? initialSummary,
        string backLabel,
        IPixivApiClient apiClient,
        IPixivStorageRepository storage,
        PixivRemoteImageLoader imageLoader,
        PixivDataSyncBus syncBus,
        Action navigateBack,
        Action<PixivArtwork?, long> openArtwork,
        Action<PixivArtwork?, long> readArtwork,
        Action openPixivSettings)
    {
        _artistId = artistId;
        BackLabel = backLabel;
        _apiClient = apiClient;
        _storage = storage;
        _imageLoader = imageLoader;
        _syncBus = syncBus;
        _navigateBack = navigateBack;
        _openArtwork = openArtwork;
        _readArtwork = readArtwork;
        _openPixivSettings = openPixivSettings;

        _artistName = initialSummary?.Name ?? $"Artist #{artistId.ToString(CultureInfo.InvariantCulture)}";
        _artistAccount = initialSummary?.Account ?? string.Empty;
        _artistAvatarUrl = initialSummary?.AvatarUrl;

        _syncBus.SavedArtworksChanged += OnSavedArtworksChanged;
        _syncBus.SavedArtistsChanged += OnSavedArtistsChanged;
        _syncBus.DownloadStatesChanged += OnDownloadStatesChanged;

        _ = LoadAsync();
    }

    public string BackLabel { get; }

    public ObservableCollection<PixivArtworkCardViewModel> Artworks { get; } = [];

    public bool HasAvatar => AvatarBitmap is not null;
    public bool HasAccount => !string.IsNullOrWhiteSpace(ArtistAccount);
    public string AccountHandle => HasAccount ? $"@{ArtistAccount}" : string.Empty;
    public bool HasComment => !string.IsNullOrWhiteSpace(Profile?.Comment);
    public string Comment => Profile?.Comment ?? string.Empty;
    public bool HasCounts => Profile is not null && (Profile.TotalIllusts > 0 || Profile.TotalManga > 0);
    public string WorksCountBadgeText => Profile is null
        ? string.Empty
        : $"{(Profile.TotalIllusts + Profile.TotalManga).ToString("N0", CultureInfo.InvariantCulture)} works";

    public string SaveArtistLabel => IsArtistSaved ? "Saved Artist" : "Save Artist";
    public bool HasArtworks => Artworks.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool ShowEmptyState => !IsLoading && !RequiresAuth && !HasError && !HasArtworks;

    partial void OnProfileChanged(PixivArtistProfile? value)
    {
        if (value is not null)
        {
            ArtistName = value.Name;
            ArtistAccount = value.Account;
            ArtistAvatarUrl = value.AvatarUrl;
        }

        OnPropertyChanged(nameof(HasComment));
        OnPropertyChanged(nameof(Comment));
        OnPropertyChanged(nameof(HasCounts));
        OnPropertyChanged(nameof(WorksCountBadgeText));
    }

    partial void OnArtistAccountChanged(string value)
    {
        OnPropertyChanged(nameof(HasAccount));
        OnPropertyChanged(nameof(AccountHandle));
    }

    partial void OnAvatarBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasAvatar));
    partial void OnIsArtistSavedChanged(bool value) => OnPropertyChanged(nameof(SaveArtistLabel));
    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyState));
    partial void OnRequiresAuthChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyState));
    partial void OnErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    [RelayCommand]
    private void GoBack() => _navigateBack();

    [RelayCommand]
    private void OpenPixivSettings() => _openPixivSettings();

    [RelayCommand]
    private async Task ToggleSaveArtistAsync()
    {
        if (IsArtistSaved)
        {
            await _storage.RemoveSavedArtistAsync(_artistId).ConfigureAwait(true);
            IsArtistSaved = false;
        }
        else
        {
            await _storage.SaveArtistAsync(new PixivSavedArtistRecord(
                _artistId,
                ArtistName,
                ArtistAccount,
                ArtistAvatarUrl,
                DateTimeOffset.UtcNow)).ConfigureAwait(true);
            IsArtistSaved = true;
        }

        _syncBus.NotifySavedArtistsChanged();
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
            PixivArtworkPageResult page = await _apiClient
                .GetArtistArtworksAsync(_artistId, _nextUrl)
                .ConfigureAwait(true);

            IReadOnlySet<long> savedIds = await _storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);
            var existing = Artworks.Select(static a => a.ArtworkId).ToHashSet();

            foreach (PixivArtwork artwork in page.Artworks)
            {
                if (existing.Add(artwork.Id))
                {
                    Artworks.Add(new PixivArtworkCardViewModel(
                        artwork,
                        savedIds.Contains(artwork.Id),
                        _imageLoader,
                        _openArtwork,
                        ToggleArtworkSaveAsync,
                        readArtwork: _readArtwork,
                        downloadBridge: _syncBus.DownloadBridge));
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

    private async Task LoadAsync()
    {
        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prev = Interlocked.Exchange(ref _loadCts, nextCts);
        prev?.Cancel();
        prev?.Dispose();
        CancellationToken ct = nextCts.Token;

        IsLoading = true;
        ErrorMessage = null;
        RequiresAuth = false;

        try
        {
            IsArtistSaved = await _storage.IsArtistSavedAsync(_artistId, ct).ConfigureAwait(true);

            Task<PixivArtistProfile> profileTask = _apiClient.GetArtistProfileAsync(_artistId, ct);
            Task<PixivArtworkPageResult> artworksTask = _apiClient.GetArtistArtworksAsync(_artistId, cancellationToken: ct);
            Task<IReadOnlySet<long>> savedIdsTask = _storage.GetSavedArtworkIdsAsync(ct);

            await Task.WhenAll(profileTask, artworksTask, savedIdsTask).ConfigureAwait(true);
            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            Profile = profileTask.Result;
            if (!string.IsNullOrWhiteSpace(Profile.AvatarUrl))
            {
                _ = LoadAvatarAsync(Profile.AvatarUrl, ct);
            }

            IReadOnlySet<long> savedIds = savedIdsTask.Result;
            Artworks.Clear();
            foreach (PixivArtwork artwork in artworksTask.Result.Artworks)
            {
                Artworks.Add(new PixivArtworkCardViewModel(
                    artwork,
                    savedIds.Contains(artwork.Id),
                    _imageLoader,
                    _openArtwork,
                    ToggleArtworkSaveAsync,
                    readArtwork: _readArtwork,
                    downloadBridge: _syncBus.DownloadBridge));
            }

            _nextUrl = artworksTask.Result.NextUrl;
            CanLoadMore = !string.IsNullOrWhiteSpace(_nextUrl);
            OnPropertyChanged(nameof(HasArtworks));
        }
        catch (OperationCanceledException)
        {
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
            CrashLogger.LogException("PixivArtistProfileViewModel.LoadAsync", ex, $"ArtistId={_artistId}");
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Could not load artist profile: {ex.Message}";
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

    private async Task LoadAvatarAsync(string avatarUrl, CancellationToken ct)
    {
        Bitmap? bmp = await _imageLoader.LoadAsync(avatarUrl, ct).ConfigureAwait(true);
        if (!ct.IsCancellationRequested && !_disposed)
        {
            AvatarBitmap = bmp;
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

    private void OnDownloadStatesChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || _syncBus.DownloadBridge is not { } bridge)
            {
                return;
            }

            foreach (PixivArtworkCardViewModel card in Artworks)
            {
                card.DownloadStatus = bridge.GetArtworkDownloadStatus(card.ArtworkId);
            }
        });
    }

    private void OnSavedArtworksChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => _ = SyncSavedArtworksAsync());

    private async Task SyncSavedArtworksAsync()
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

    private void OnSavedArtistsChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => _ = RefreshSavedArtistFlagAsync());

    private async Task RefreshSavedArtistFlagAsync()
    {
        if (_disposed)
        {
            return;
        }

        IsArtistSaved = await _storage.IsArtistSavedAsync(_artistId).ConfigureAwait(true);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _syncBus.SavedArtworksChanged -= OnSavedArtworksChanged;
        _syncBus.SavedArtistsChanged -= OnSavedArtistsChanged;
        _syncBus.DownloadStatesChanged -= OnDownloadStatesChanged;

        CancellationTokenSource? cts = Interlocked.Exchange(ref _loadCts, null);
        cts?.Cancel();
        cts?.Dispose();
    }
}
