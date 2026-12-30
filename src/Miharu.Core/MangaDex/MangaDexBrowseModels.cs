using Miharu.Core.Models;
using Miharu.Core.Sorting;

namespace Miharu.Core.MangaDex;

/// <summary>
/// Sort fields supported by the MangaDex REST API v5 <c>GET /manga</c> endpoint.
/// </summary>
public enum MangaDexBrowseSortField
{
    LatestUploaded = 0,
    MostFollowed = 1,
    HighestRated = 2,
    Relevance = 3,
    RecentlyAdded = 4
}

/// <summary>
/// Client-side sort fields supported on the offline-first MangaDex <c>Saved</c> tab.
/// </summary>
public enum MangaDexSavedSortField
{
    SavedDate = 0,
    Title = 1,
    UnreadCount = 2
}

/// <summary>
/// Tri-state tag filter mode in the MangaDex Filter popup.
/// </summary>
public enum MangaDexTagFilterState
{
    Neutral = 0,
    Include = 1,
    Exclude = 2
}

/// <summary>
/// Pure helper methods for MangaDex sort fields.
/// </summary>
public static class MangaDexSortHelper
{
    public static string ToApiOrderKey(this MangaDexBrowseSortField field, bool hasTitleQuery) => field switch
    {
        MangaDexBrowseSortField.LatestUploaded => "latestUploadedChapter",
        MangaDexBrowseSortField.HighestRated => "rating",
        MangaDexBrowseSortField.RecentlyAdded => "createdAt",
        MangaDexBrowseSortField.Relevance => hasTitleQuery ? "relevance" : "followedCount",
        _ => "followedCount"
    };

    public static string GetDisplayLabel(this MangaDexBrowseSortField field) => field switch
    {
        MangaDexBrowseSortField.LatestUploaded => "Latest Uploaded",
        MangaDexBrowseSortField.HighestRated => "Highest Rated",
        MangaDexBrowseSortField.Relevance => "Relevance",
        MangaDexBrowseSortField.RecentlyAdded => "Recently Added",
        _ => "Most Followed"
    };

    public static string GetDisplayLabel(this MangaDexSavedSortField field) => field switch
    {
        MangaDexSavedSortField.Title => "Title (A–Z)",
        MangaDexSavedSortField.UnreadCount => "Unread Count",
        _ => "Saved Date"
    };

    public static MangaDexBrowseSortField ResolveDefaultSortForTab(MangaDexBrowseTab tab, bool hasTitleQuery) => tab switch
    {
        MangaDexBrowseTab.Latest => MangaDexBrowseSortField.LatestUploaded,
        MangaDexBrowseTab.Search when hasTitleQuery => MangaDexBrowseSortField.Relevance,
        _ => MangaDexBrowseSortField.MostFollowed
    };
}

/// <summary>
/// Immutable query specification for both remote MangaDex API v5 browsing and offline <c>Saved</c> filtering/sorting.
/// </summary>
public sealed record MangaDexBrowseQuery(
    string? TitleQuery = null,
    string? Status = null,
    string? PublicationDemographic = null,
    IReadOnlyList<string>? ContentRatings = null,
    IReadOnlyList<string>? Languages = null,
    IReadOnlyList<MangaDexTag>? IncludedTags = null,
    IReadOnlyList<MangaDexTag>? ExcludedTags = null,
    string? AuthorId = null,
    string? AuthorName = null,
    string? ArtistId = null,
    string? ArtistName = null,
    MangaDexBrowseSortField SortField = MangaDexBrowseSortField.LatestUploaded,
    SortDirection SortDirection = SortDirection.Descending,
    bool RequireAvailableChapters = false)
{
    public IReadOnlyList<string> SafeContentRatings => ContentRatings ?? [];
    public IReadOnlyList<string> SafeLanguages => Languages ?? [];
    public IReadOnlyList<MangaDexTag> SafeIncludedTags => IncludedTags ?? [];
    public IReadOnlyList<MangaDexTag> SafeExcludedTags => ExcludedTags ?? [];

    public bool HasNormalizedStatus =>
        !string.IsNullOrWhiteSpace(Status) &&
        !string.Equals(Status.Trim(), "all", StringComparison.OrdinalIgnoreCase);

    public bool HasNormalizedDemographic =>
        !string.IsNullOrWhiteSpace(PublicationDemographic) &&
        !string.Equals(PublicationDemographic.Trim(), "all", StringComparison.OrdinalIgnoreCase);

    public bool HasContentRatingOverride(IReadOnlyList<string> defaultRatings)
    {
        if (ContentRatings is null || ContentRatings.Count == 0)
        {
            return false;
        }

        string[] sanitizedSelected = MangaDexContentRating.SanitizeRatings(ContentRatings);
        string[] sanitizedDefault = MangaDexContentRating.SanitizeRatings(defaultRatings);
        if (sanitizedSelected.Length != sanitizedDefault.Length)
        {
            return true;
        }

        return !sanitizedSelected.ToHashSet(StringComparer.OrdinalIgnoreCase)
            .SetEquals(sanitizedDefault);
    }

    public bool HasActiveRemoteFilters(IReadOnlyList<string> defaultRatings) =>
        HasNormalizedStatus ||
        HasNormalizedDemographic ||
        HasContentRatingOverride(defaultRatings) ||
        SafeIncludedTags.Count > 0 ||
        SafeExcludedTags.Count > 0 ||
        !string.IsNullOrWhiteSpace(AuthorId) ||
        !string.IsNullOrWhiteSpace(ArtistId);

    public bool HasActiveSavedFilters(IReadOnlyList<string> defaultRatings) =>
        HasNormalizedStatus ||
        HasContentRatingOverride(defaultRatings);

    /// <summary>
    /// Evaluates offline-persisted <see cref="MangaDexSavedMangaRecord"/> metadata against
    /// Status, Content Rating, and optional Title search text.
    /// </summary>
    public bool MatchesSavedRecord(MangaDexSavedMangaRecord record, string? searchOverride = null)
    {
        ArgumentNullException.ThrowIfNull(record);

        string? search = string.IsNullOrWhiteSpace(searchOverride) ? TitleQuery : searchOverride;
        if (!string.IsNullOrWhiteSpace(search))
        {
            string trimmed = search.Trim();
            bool matchesTitle = record.Title.Contains(trimmed, StringComparison.OrdinalIgnoreCase);
            bool matchesAuthor = !string.IsNullOrWhiteSpace(record.Author) && record.Author.Contains(trimmed, StringComparison.OrdinalIgnoreCase);
            bool matchesArtist = !string.IsNullOrWhiteSpace(record.Artist) && record.Artist.Contains(trimmed, StringComparison.OrdinalIgnoreCase);
            if (!matchesTitle && !matchesAuthor && !matchesArtist)
            {
                return false;
            }
        }

        if (HasNormalizedStatus)
        {
            if (string.IsNullOrWhiteSpace(record.Status) ||
                !string.Equals(record.Status.Trim(), Status!.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (ContentRatings is { Count: > 0 })
        {
            string[] allowed = MangaDexContentRating.SanitizeRatings(ContentRatings);
            string recRating = string.IsNullOrWhiteSpace(record.ContentRating)
                ? MangaDexContentRating.Safe
                : record.ContentRating.Trim().ToLowerInvariant();
            if (!allowed.Contains(recRating, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    public static IReadOnlyList<MangaDexSavedMangaRecord> SortSavedRecords(
        IEnumerable<MangaDexSavedMangaRecord> records,
        MangaDexSavedSortField field,
        SortDirection direction)
    {
        ArgumentNullException.ThrowIfNull(records);
        bool descending = direction == SortDirection.Descending;

        return field switch
        {
            MangaDexSavedSortField.Title => descending
                ? records
                    .OrderByDescending(static r => r.Title, NaturalStringComparer.OrdinalIgnoreCase)
                    .ThenByDescending(static r => r.SavedAtUtc)
                    .ToList()
                : records
                    .OrderBy(static r => r.Title, NaturalStringComparer.OrdinalIgnoreCase)
                    .ThenByDescending(static r => r.SavedAtUtc)
                    .ToList(),

            MangaDexSavedSortField.UnreadCount => descending
                ? records
                    .OrderByDescending(static r => r.SafeUnreadCount)
                    .ThenBy(static r => r.Title, NaturalStringComparer.OrdinalIgnoreCase)
                    .ToList()
                : records
                    .OrderBy(static r => r.SafeUnreadCount)
                    .ThenBy(static r => r.Title, NaturalStringComparer.OrdinalIgnoreCase)
                    .ToList(),

            _ => descending
                ? records
                    .OrderByDescending(static r => r.SavedAtUtc)
                    .ThenBy(static r => r.Title, NaturalStringComparer.OrdinalIgnoreCase)
                    .ToList()
                : records
                    .OrderBy(static r => r.SavedAtUtc)
                    .ThenBy(static r => r.Title, NaturalStringComparer.OrdinalIgnoreCase)
                    .ToList()
        };
    }
}
