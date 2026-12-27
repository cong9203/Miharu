namespace Miharu.Desktop.Services;

/// <summary>
/// Lightweight in-process change bus synchronizing app-local Pixiv Saved Artworks, Saved Artists,
/// Favorite Tags, and authentication state across Pixiv views without coupling to the local Library.
/// </summary>
public sealed class PixivDataSyncBus
{
    public event EventHandler? SavedArtworksChanged;
    public event EventHandler? SavedArtistsChanged;
    public event EventHandler? FavoriteTagsChanged;
    public event EventHandler? AuthStateChanged;

    public void NotifySavedArtworksChanged() => SavedArtworksChanged?.Invoke(this, EventArgs.Empty);
    public void NotifySavedArtistsChanged() => SavedArtistsChanged?.Invoke(this, EventArgs.Empty);
    public void NotifyFavoriteTagsChanged() => FavoriteTagsChanged?.Invoke(this, EventArgs.Empty);
    public void NotifyAuthStateChanged() => AuthStateChanged?.Invoke(this, EventArgs.Empty);
}
