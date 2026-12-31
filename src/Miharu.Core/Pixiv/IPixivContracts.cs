namespace Miharu.Core.Pixiv;

/// <summary>
/// Manages Pixiv OAuth Refresh Token exchange, validation, and transparent access-token auto-renewal.
/// </summary>
public interface IPixivAuthService
{
    bool HasRefreshToken { get; }

    string? CurrentUserName { get; }

    void ConfigureRefreshToken(string? refreshToken);

    Task<PixivAuthValidationResult> ValidateRefreshTokenAsync(
        string refreshToken,
        CancellationToken cancellationToken = default);

    Task<string> GetValidAccessTokenAsync(CancellationToken cancellationToken = default);

    void InvalidateAccessToken();
}

/// <summary>
/// Client for Pixiv App API browsing, search, details, related artworks, artist profiles, and public Tag AJAX metadata.
/// </summary>
public interface IPixivApiClient
{
    Task<PixivArtworkPageResult> GetFollowingArtworksAsync(
        string? nextUrl = null,
        CancellationToken cancellationToken = default);

    Task<PixivArtworkPageResult> GetRecommendedArtworksAsync(
        PixivAgeFilter? ageFilter = null,
        string? nextUrl = null,
        CancellationToken cancellationToken = default);

    Task<PixivArtworkPageResult> GetRankingsAsync(
        PixivAgeFilter ageFilter,
        PixivRankingPeriod period,
        string? nextUrl = null,
        CancellationToken cancellationToken = default);

    Task<PixivArtworkPageResult> SearchArtworksAsync(
        string query,
        PixivSearchScope scope,
        PixivAgeFilter? ageFilter = null,
        string? nextUrl = null,
        CancellationToken cancellationToken = default);

    Task<PixivArtistSearchResult> SearchArtistsAsync(
        string query,
        string? nextUrl = null,
        CancellationToken cancellationToken = default);

    Task<PixivArtwork> GetArtworkDetailAsync(
        long artworkId,
        CancellationToken cancellationToken = default);

    Task<PixivArtworkPageResult> GetRelatedArtworksAsync(
        long artworkId,
        string? nextUrl = null,
        CancellationToken cancellationToken = default);

    Task<PixivArtistProfile> GetArtistProfileAsync(
        long artistId,
        CancellationToken cancellationToken = default);

    Task<PixivArtworkPageResult> GetArtistArtworksAsync(
        long artistId,
        string? nextUrl = null,
        CancellationToken cancellationToken = default);

    Task<PixivTagInfo> GetTagInfoAsync(
        string tagName,
        PixivAgeFilter? ageFilter = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Streams Pixiv CDN (<c>i.pximg.net</c>) artwork and thumbnail images with required Referer headers.
/// </summary>
public interface IPixivImageClient
{
    Task<Stream> OpenImageStreamAsync(string imageUrl, CancellationToken cancellationToken = default);

    Task<long> DownloadImageToFileAsync(
        string imageUrl,
        string destinationPath,
        Action<long>? onBytesReceived = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Dedicated SQLite repository for app-local Pixiv Saved Artworks, Saved Artists, and Favorite Tags.
/// Strictly decoupled from offline library tables (<c>LibraryRoots</c>, <c>Series</c>, <c>Chapters</c>, <c>ReadingProgress</c>).
/// </summary>
public interface IPixivStorageRepository
{
    Task<IReadOnlyList<PixivSavedArtworkRecord>> GetSavedArtworksAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlySet<long>> GetSavedArtworkIdsAsync(CancellationToken cancellationToken = default);
    Task<bool> IsArtworkSavedAsync(long artworkId, CancellationToken cancellationToken = default);
    Task SaveArtworkAsync(PixivSavedArtworkRecord record, CancellationToken cancellationToken = default);
    Task RemoveSavedArtworkAsync(long artworkId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PixivSavedArtistRecord>> GetSavedArtistsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlySet<long>> GetSavedArtistIdsAsync(CancellationToken cancellationToken = default);
    Task<bool> IsArtistSavedAsync(long artistId, CancellationToken cancellationToken = default);
    Task SaveArtistAsync(PixivSavedArtistRecord record, CancellationToken cancellationToken = default);
    Task RemoveSavedArtistAsync(long artistId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PixivFavoriteTagRecord>> GetFavoriteTagsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlySet<string>> GetFavoriteTagNamesAsync(CancellationToken cancellationToken = default);
    Task<bool> IsTagFavoritedAsync(string tagName, CancellationToken cancellationToken = default);
    Task AddFavoriteTagAsync(PixivFavoriteTagRecord record, CancellationToken cancellationToken = default);
    Task RemoveFavoriteTagAsync(string tagName, CancellationToken cancellationToken = default);
}
