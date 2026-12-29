using Miharu.Core.Sorting;

namespace Miharu.Core.Models;

/// <summary>
/// Supported card/list layout modes across Library, Favorites, and Pixiv browse views.
/// </summary>
public enum BrowseViewMode
{
    Large,
    Small,
    List
}

/// <summary>
/// Aggregate reading status of a local manga series.
/// </summary>
public enum ReadingStatus
{
    Unread,
    Reading,
    Completed
}

/// <summary>
/// Filter predicate for series reading status in the toolbar Filter popup.
/// </summary>
public enum ReadingStatusFilter
{
    All,
    Unread,
    Reading,
    Completed
}

/// <summary>
/// Sort order direction shared by Library and Pixiv 2-section Sort dropdowns.
/// </summary>
public enum SortDirection
{
    Ascending,
    Descending
}

/// <summary>
/// Primary sort field for local Library and Favorites views.
/// </summary>
public enum LibrarySortField
{
    Title,
    RecentlyAdded,
    RecentlyRead
}

/// <summary>
/// Primary sort field for Pixiv browse views (including native API/ranking order).
/// </summary>
public enum PixivSortField
{
    Default,
    Title,
    RecentlyAdded
}

/// <summary>
/// Active toolbar filter criteria for local Library and Favorites views.
/// </summary>
public sealed record LibraryFilterCriteria(
    string? Author = null,
    string? Tag = null,
    ReadingStatusFilter ReadingStatus = ReadingStatusFilter.All)
{
    public static readonly LibraryFilterCriteria Empty = new();

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(Author) ||
        !string.IsNullOrWhiteSpace(Tag) ||
        ReadingStatus != ReadingStatusFilter.All;

    public bool Matches(string? author, string? tags, ReadingStatus status)
    {
        if (!string.IsNullOrWhiteSpace(Author) && !MatchesDelimitedToken(author, Author))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(Tag) && !MatchesDelimitedToken(tags, Tag))
        {
            return false;
        }

        if (ReadingStatus != ReadingStatusFilter.All)
        {
            ReadingStatus expected = ReadingStatus switch
            {
                ReadingStatusFilter.Unread => Models.ReadingStatus.Unread,
                ReadingStatusFilter.Reading => Models.ReadingStatus.Reading,
                ReadingStatusFilter.Completed => Models.ReadingStatus.Completed,
                _ => status
            };

            if (status != expected)
            {
                return false;
            }
        }

        return true;
    }

    public static ReadingStatus ComputeReadingStatus(SeriesProgressSummary? progress)
    {
        if (progress is null || progress.TotalChapters <= 0)
        {
            return Models.ReadingStatus.Unread;
        }

        if (progress.CompletedChapters >= progress.TotalChapters)
        {
            return Models.ReadingStatus.Completed;
        }

        if (progress.CompletedChapters > 0 || progress.StartedChapters > 0 || progress.ReadPages > 0)
        {
            return Models.ReadingStatus.Reading;
        }

        return Models.ReadingStatus.Unread;
    }

    public static IReadOnlyList<string> ExtractDistinctTokens(IEnumerable<string?> rawValues)
    {
        ArgumentNullException.ThrowIfNull(rawValues);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string? raw in rawValues)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            foreach (string token in raw.Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                set.Add(token);
            }
        }

        return set.OrderBy(static token => token, NaturalStringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static bool MatchesDelimitedToken(string? source, string target)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return false;
        }

        string expected = target.Trim();
        foreach (string token in source.Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(token, expected, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// Active toolbar filter criteria for online Pixiv browse views (Author/Artist and Tag only).
/// </summary>
public sealed record PixivFilterCriteria(
    string? Author = null,
    string? Tag = null)
{
    public static readonly PixivFilterCriteria Empty = new();

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(Author) ||
        !string.IsNullOrWhiteSpace(Tag);

    public bool Matches(string? artistName, IReadOnlyList<string>? tags)
    {
        if (!string.IsNullOrWhiteSpace(Author))
        {
            if (string.IsNullOrWhiteSpace(artistName) ||
                !string.Equals(artistName.Trim(), Author.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(Tag))
        {
            if (tags is null || tags.Count == 0)
            {
                return false;
            }

            string expected = Tag.Trim();
            bool matched = false;
            for (int i = 0; i < tags.Count; i++)
            {
                if (string.Equals(tags[i].Trim(), expected, StringComparison.OrdinalIgnoreCase))
                {
                    matched = true;
                    break;
                }
            }

            if (!matched)
            {
                return false;
            }
        }

        return true;
    }

    public static IReadOnlyList<string> ExtractDistinctAuthors(IEnumerable<string?> artists)
    {
        ArgumentNullException.ThrowIfNull(artists);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string? artist in artists)
        {
            if (!string.IsNullOrWhiteSpace(artist))
            {
                set.Add(artist.Trim());
            }
        }

        return set.OrderBy(static a => a, NaturalStringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static IReadOnlyList<string> ExtractDistinctTags(IEnumerable<IReadOnlyList<string>?> tagLists)
    {
        ArgumentNullException.ThrowIfNull(tagLists);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (IReadOnlyList<string>? tagList in tagLists)
        {
            if (tagList is null)
            {
                continue;
            }

            for (int i = 0; i < tagList.Count; i++)
            {
                string trimmed = tagList[i].Trim();
                if (!string.IsNullOrEmpty(trimmed))
                {
                    set.Add(trimmed);
                }
            }
        }

        return set.OrderBy(static t => t, NaturalStringComparer.OrdinalIgnoreCase).ToArray();
    }
}

/// <summary>
/// Pure client-side 2-part sorting helpers for local Library and Pixiv browse lists.
/// </summary>
public static class BrowseSortHelper
{
    public static IEnumerable<T> SortLibrary<T>(
        IEnumerable<T> items,
        LibrarySortField field,
        SortDirection direction,
        Func<T, string> sortTitleSelector,
        Func<T, string> titleSelector,
        Func<T, DateTimeOffset> createdAtSelector,
        Func<T, DateTimeOffset?> lastReadAtSelector)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(sortTitleSelector);
        ArgumentNullException.ThrowIfNull(titleSelector);
        ArgumentNullException.ThrowIfNull(createdAtSelector);
        ArgumentNullException.ThrowIfNull(lastReadAtSelector);

        bool descending = direction == SortDirection.Descending;

        return field switch
        {
            LibrarySortField.RecentlyAdded => descending
                ? items
                    .OrderByDescending(createdAtSelector)
                    .ThenBy(sortTitleSelector, NaturalStringComparer.OrdinalIgnoreCase)
                : items
                    .OrderBy(createdAtSelector)
                    .ThenBy(sortTitleSelector, NaturalStringComparer.OrdinalIgnoreCase),

            LibrarySortField.RecentlyRead => descending
                ? items
                    .OrderByDescending(item => lastReadAtSelector(item).HasValue)
                    .ThenByDescending(item => lastReadAtSelector(item) ?? DateTimeOffset.MinValue)
                    .ThenBy(sortTitleSelector, NaturalStringComparer.OrdinalIgnoreCase)
                : items
                    .OrderByDescending(item => lastReadAtSelector(item).HasValue)
                    .ThenBy(item => lastReadAtSelector(item) ?? DateTimeOffset.MaxValue)
                    .ThenBy(sortTitleSelector, NaturalStringComparer.OrdinalIgnoreCase),

            _ => descending
                ? items
                    .OrderByDescending(sortTitleSelector, NaturalStringComparer.OrdinalIgnoreCase)
                    .ThenByDescending(titleSelector, NaturalStringComparer.OrdinalIgnoreCase)
                : items
                    .OrderBy(sortTitleSelector, NaturalStringComparer.OrdinalIgnoreCase)
                    .ThenBy(titleSelector, NaturalStringComparer.OrdinalIgnoreCase)
        };
    }

    public static IEnumerable<T> SortPixiv<T>(
        IEnumerable<T> items,
        PixivSortField field,
        SortDirection direction,
        Func<T, int> originalIndexSelector,
        Func<T, string> titleSelector,
        Func<T, DateTimeOffset> addedAtSelector)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(originalIndexSelector);
        ArgumentNullException.ThrowIfNull(titleSelector);
        ArgumentNullException.ThrowIfNull(addedAtSelector);

        bool descending = direction == SortDirection.Descending;

        return field switch
        {
            PixivSortField.Title => descending
                ? items
                    .OrderByDescending(titleSelector, NaturalStringComparer.OrdinalIgnoreCase)
                    .ThenBy(originalIndexSelector)
                : items
                    .OrderBy(titleSelector, NaturalStringComparer.OrdinalIgnoreCase)
                    .ThenBy(originalIndexSelector),

            PixivSortField.RecentlyAdded => descending
                ? items
                    .OrderByDescending(addedAtSelector)
                    .ThenBy(originalIndexSelector)
                : items
                    .OrderBy(addedAtSelector)
                    .ThenBy(originalIndexSelector),

            _ => descending
                ? items.OrderByDescending(originalIndexSelector)
                : items.OrderBy(originalIndexSelector)
        };
    }
}
