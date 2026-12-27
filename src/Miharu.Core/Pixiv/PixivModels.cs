namespace Miharu.Core.Pixiv;

/// <summary>
/// Image size URLs for a single page of a Pixiv artwork.
/// </summary>
public sealed record PixivPageImageUrls(
    string SquareMedium,
    string Medium,
    string Large,
    string Original)
{
    /// <summary>
    /// Maps the requested <see cref="PixivReadingQuality"/> to the corresponding Pixiv server URL
    /// with graceful fallbacks when a tier is absent or when an artwork is an <c>ugoira</c>.
    /// </summary>
    public string ResolveUrl(PixivReadingQuality quality, bool isUgoira = false)
    {
        if (isUgoira)
        {
            return quality == PixivReadingQuality.Fast
                ? FirstNonEmpty(Medium, Large, SquareMedium, Original)
                : FirstNonEmpty(Large, Medium, SquareMedium, Original);
        }

        return quality switch
        {
            PixivReadingQuality.Fast => FirstNonEmpty(Medium, Large, SquareMedium, Original),
            PixivReadingQuality.Good => FirstNonEmpty(Large, Medium, Original, SquareMedium),
            PixivReadingQuality.Original => FirstNonEmpty(Original, Large, Medium, SquareMedium),
            _ => FirstNonEmpty(Large, Medium, Original, SquareMedium)
        };
    }

    private static string FirstNonEmpty(params string?[] candidates)
    {
        foreach (string? candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate;
            }
        }

        return string.Empty;
    }
}

/// <summary>
/// Represents a Pixiv artwork tag with optional localized translation.
/// </summary>
public sealed record PixivTag(string Name, string? TranslatedName = null);

/// <summary>
/// Compact artist descriptor attached to artworks, search results, and saved artists.
/// </summary>
public sealed record PixivArtistSummary(
    long Id,
    string Name,
    string Account,
    string? AvatarUrl = null);

/// <summary>
/// Full artist profile returned by Pixiv <c>/v1/user/detail</c>.
/// </summary>
public sealed record PixivArtistProfile(
    long Id,
    string Name,
    string Account,
    string? AvatarUrl,
    string? BackgroundImageUrl,
    string? Comment,
    int TotalIllusts,
    int TotalManga);

/// <summary>
/// Complete online Pixiv artwork metadata and ordered page image URLs.
/// </summary>
public sealed record PixivArtwork(
    long Id,
    string Title,
    string Caption,
    PixivArtistSummary Artist,
    string ThumbnailUrl,
    IReadOnlyList<PixivPageImageUrls> Pages,
    IReadOnlyList<PixivTag> Tags,
    int PageCount,
    int Width,
    int Height,
    int TotalView,
    int TotalBookmarks,
    int XRestrict,
    DateTimeOffset CreatedAtUtc,
    string IllustType = "illust")
{
    public bool IsUgoira => string.Equals(IllustType, "ugoira", StringComparison.OrdinalIgnoreCase);

    public bool IsR18 => XRestrict > 0;
}

/// <summary>
/// Paginated batch of Pixiv artworks with optional <c>next_url</c> continuation cursor.
/// </summary>
public sealed record PixivArtworkPageResult(
    IReadOnlyList<PixivArtwork> Artworks,
    string? NextUrl);

/// <summary>
/// Paginated artist search result containing matching artists and preview artworks.
/// </summary>
public sealed record PixivArtistSearchResult(
    IReadOnlyList<PixivArtistSummary> Artists,
    IReadOnlyList<PixivArtwork> PreviewArtworks,
    string? NextUrl);

/// <summary>
/// Tag metadata fetched from Pixiv's public AJAX endpoints (<c>/ajax/search/tags/{tag}</c> and <c>/ajax/search/artworks/{tag}</c>).
/// </summary>
public sealed record PixivTagInfo(
    string TagName,
    string? TranslatedName,
    string? Description,
    string? CoverImageUrl,
    int? TotalArtworkCount);

/// <summary>
/// Active in-memory OAuth access session returned by Pixiv OAuth token exchange.
/// </summary>
public sealed record PixivAuthSession(
    string AccessToken,
    string RefreshToken,
    DateTimeOffset ExpiresAtUtc,
    long UserId,
    string UserName,
    string UserAccount);

/// <summary>
/// Result of validating a Pixiv OAuth Refresh Token from Settings.
/// </summary>
public sealed record PixivAuthValidationResult(
    bool IsValid,
    string? UserName,
    long? UserId,
    string? UpdatedRefreshToken,
    string? ErrorMessage);

/// <summary>
/// App-local SQLite record for a Saved Pixiv Artwork (strictly decoupled from offline Library tables).
/// </summary>
public sealed record PixivSavedArtworkRecord(
    long ArtworkId,
    string Title,
    long ArtistId,
    string ArtistName,
    string ThumbnailUrl,
    int PageCount,
    int XRestrict,
    DateTimeOffset SavedAtUtc);

/// <summary>
/// App-local SQLite record for a Saved Pixiv Artist (strictly decoupled from offline Library tables).
/// </summary>
public sealed record PixivSavedArtistRecord(
    long ArtistId,
    string Name,
    string Account,
    string? AvatarUrl,
    DateTimeOffset SavedAtUtc);

/// <summary>
/// App-local SQLite record for a Favorite Pixiv Tag (strictly decoupled from offline Library tables).
/// </summary>
public sealed record PixivFavoriteTagRecord(
    string TagName,
    string? TranslatedName,
    DateTimeOffset AddedAtUtc);
