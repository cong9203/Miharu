namespace Miharu.Desktop.Services;

/// <summary>
/// Lightweight in-process change bus synchronizing app-local Pixiv Saved Artworks, Saved Artists,
/// Favorite Tags, and authentication state across Pixiv views without coupling to the local Library.
/// </summary>
public sealed class PixivDataSyncBus
{
    private PixivDownloadBridge? _downloadBridge;

    public event EventHandler? SavedArtworksChanged;
    public event EventHandler? SavedArtistsChanged;
    public event EventHandler? FavoriteTagsChanged;
    public event EventHandler? AuthStateChanged;
    public event EventHandler? DownloadStatesChanged;

    public PixivDownloadBridge? DownloadBridge => _downloadBridge;

    public void AttachDownloadBridge(PixivDownloadBridge bridge)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        if (_downloadBridge is not null)
        {
            _downloadBridge.PixivDownloadStatesChanged -= OnBridgeDownloadStatesChanged;
        }

        _downloadBridge = bridge;
        _downloadBridge.PixivDownloadStatesChanged += OnBridgeDownloadStatesChanged;
    }

    public void NotifySavedArtworksChanged() => SavedArtworksChanged?.Invoke(this, EventArgs.Empty);
    public void NotifySavedArtistsChanged() => SavedArtistsChanged?.Invoke(this, EventArgs.Empty);
    public void NotifyFavoriteTagsChanged() => FavoriteTagsChanged?.Invoke(this, EventArgs.Empty);
    public void NotifyAuthStateChanged() => AuthStateChanged?.Invoke(this, EventArgs.Empty);

    private void OnBridgeDownloadStatesChanged(object? sender, EventArgs e) =>
        DownloadStatesChanged?.Invoke(this, EventArgs.Empty);
}
