using System.Collections.ObjectModel;
using Miharu.Core.Models;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Centralized layout dimensions for <see cref="BrowseViewMode"/> across Library, Favorites, and Pixiv grids/lists.
/// </summary>
public static class BrowseViewMetrics
{
    public const double LargeMinItemWidth = 196.0;
    public const double LargeMaxItemWidth = 248.0;
    public const double LargeSpacing = 16.0;

    public const double SmallMinItemWidth = 144.0;
    public const double SmallMaxItemWidth = 176.0;
    public const double SmallSpacing = 12.0;

    public const double ListLineSpacing = 8.0;

    public static readonly IReadOnlyList<int> GridSkeletonItems = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];
    public static readonly IReadOnlyList<int> ListSkeletonItems = [0, 1, 2, 3, 4, 5];

    public static double GetGridMinItemWidth(BrowseViewMode mode) =>
        mode == BrowseViewMode.Small ? SmallMinItemWidth : LargeMinItemWidth;

    public static double GetGridMaxItemWidth(BrowseViewMode mode) =>
        mode == BrowseViewMode.Small ? SmallMaxItemWidth : LargeMaxItemWidth;

    public static double GetGridSpacing(BrowseViewMode mode) =>
        mode == BrowseViewMode.Small ? SmallSpacing : LargeSpacing;
}

/// <summary>
/// Common contract implemented by all Pixiv browse ViewModels (<c>Saved</c>, <c>Following</c>,
/// <c>Favorite Tag</c>, <c>Rankings</c>, <c>Search</c>) so the unified pill toolbar drives
/// dynamic filtering, 2-part sorting, and view mode switching uniformly.
/// </summary>
public interface IPixivBrowseToolbarTarget
{
    PixivFilterCriteria ActiveToolbarFilter { get; }
    PixivSortField ActiveSortField { get; }
    SortDirection ActiveSortDirection { get; }
    BrowseViewMode CurrentViewMode { get; }

    event EventHandler? FilterOptionsChanged;

    IReadOnlyList<string> GetFilterAuthorOptions();
    IReadOnlyList<string> GetFilterTagOptions();
    void ApplyToolbarFilter(PixivFilterCriteria criteria);
    void ResetToolbarFilter();
    void SetSort(PixivSortField field, SortDirection direction);
    void SetViewMode(BrowseViewMode mode);
}

/// <summary>
/// Shared client-side filter + 2-part sort projection helper for Pixiv browse collections,
/// preserving zero-flicker tail-append behavior when default order and no filters are active.
/// </summary>
public static class PixivBrowseCollectionHelper
{
    public static bool CanTailAppendDirectly(
        PixivFilterCriteria filter,
        PixivSortField sortField,
        SortDirection sortDirection) =>
        !filter.HasActiveFilters &&
        sortField == PixivSortField.Default &&
        sortDirection == SortDirection.Ascending;

    public static void Project(
        IReadOnlyList<PixivArtworkCardViewModel> rawItems,
        ObservableCollection<PixivArtworkCardViewModel> target,
        PixivFilterCriteria filter,
        PixivSortField sortField,
        SortDirection sortDirection,
        bool isSmallView)
    {
        ArgumentNullException.ThrowIfNull(rawItems);
        ArgumentNullException.ThrowIfNull(target);

        IEnumerable<PixivArtworkCardViewModel> filtered = filter.HasActiveFilters
            ? rawItems.Where(card => filter.Matches(card.ArtistName, card.TagNames))
            : rawItems;

        IEnumerable<PixivArtworkCardViewModel> ordered = BrowseSortHelper.SortPixiv(
            filtered,
            sortField,
            sortDirection,
            static c => c.OriginalOrderIndex,
            static c => c.Title,
            static c => c.AddedAtUtc);

        target.Clear();
        foreach (PixivArtworkCardViewModel card in ordered)
        {
            card.IsSmallView = isSmallView;
            target.Add(card);
        }
    }

    public static IReadOnlyList<string> ExtractAuthorOptions(IReadOnlyList<PixivArtworkCardViewModel> rawItems) =>
        PixivFilterCriteria.ExtractDistinctAuthors(rawItems.Select(static c => c.ArtistName));

    public static IReadOnlyList<string> ExtractTagOptions(IReadOnlyList<PixivArtworkCardViewModel> rawItems) =>
        PixivFilterCriteria.ExtractDistinctTags(rawItems.Select(static c => c.TagNames));
}
