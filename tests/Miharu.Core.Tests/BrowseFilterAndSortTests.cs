using Miharu.Core.Models;

namespace Miharu.Core.Tests;

public sealed class BrowseFilterAndSortTests
{
    private sealed record LibrarySample(
        string Title,
        string SortTitle,
        string? Author,
        string? Tags,
        ReadingStatus Status,
        DateTimeOffset CreatedAtUtc,
        DateTimeOffset? LastReadAtUtc);

    private sealed record PixivSample(
        int OriginalIndex,
        string Title,
        string Artist,
        IReadOnlyList<string> Tags,
        DateTimeOffset AddedAtUtc);

    [Fact]
    public void LibraryFilterCriteria_FiltersByAuthorTagReadingStatusAndReset()
    {
        var items = new[]
        {
            new LibrarySample("Alpha", "Alpha", "Alice, Bob", "Action, Fantasy", ReadingStatus.Unread, DateTimeOffset.UnixEpoch, null),
            new LibrarySample("Beta", "Beta", "Alice", "Romance, Slice of Life", ReadingStatus.Reading, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow),
            new LibrarySample("Gamma", "Gamma", "Charlie", "Action, Sci-Fi", ReadingStatus.Completed, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow)
        };

        var authorFilter = new LibraryFilterCriteria(Author: "alice");
        Assert.True(authorFilter.HasActiveFilters);
        Assert.Equal(["Alpha", "Beta"], items.Where(i => authorFilter.Matches(i.Author, i.Tags, i.Status)).Select(i => i.Title));

        var combinedFilter = new LibraryFilterCriteria(Author: "Alice", Tag: "fantasy", ReadingStatus: ReadingStatusFilter.Unread);
        Assert.Equal(["Alpha"], items.Where(i => combinedFilter.Matches(i.Author, i.Tags, i.Status)).Select(i => i.Title));

        var statusFilter = new LibraryFilterCriteria(ReadingStatus: ReadingStatusFilter.Completed);
        Assert.Equal(["Gamma"], items.Where(i => statusFilter.Matches(i.Author, i.Tags, i.Status)).Select(i => i.Title));

        LibraryFilterCriteria reset = LibraryFilterCriteria.Empty;
        Assert.False(reset.HasActiveFilters);
        Assert.Equal(3, items.Count(i => reset.Matches(i.Author, i.Tags, i.Status)));
    }

    [Fact]
    public void LibraryFilterCriteria_ComputeReadingStatus_HandlesAllStates()
    {
        Guid id = Guid.NewGuid();
        Assert.Equal(ReadingStatus.Unread, LibraryFilterCriteria.ComputeReadingStatus(null));
        Assert.Equal(ReadingStatus.Unread, LibraryFilterCriteria.ComputeReadingStatus(new SeriesProgressSummary(id, 0, 0, null)));
        Assert.Equal(ReadingStatus.Unread, LibraryFilterCriteria.ComputeReadingStatus(new SeriesProgressSummary(id, 3, 0, null, TotalPages: 90, ReadPages: 0, StartedChapters: 0)));
        Assert.Equal(ReadingStatus.Reading, LibraryFilterCriteria.ComputeReadingStatus(new SeriesProgressSummary(id, 1, 0, DateTimeOffset.UtcNow, TotalPages: 56, ReadPages: 12, StartedChapters: 1)));
        Assert.Equal(ReadingStatus.Reading, LibraryFilterCriteria.ComputeReadingStatus(new SeriesProgressSummary(id, 3, 1, DateTimeOffset.UtcNow, TotalPages: 90, ReadPages: 30, StartedChapters: 1)));
        Assert.Equal(ReadingStatus.Completed, LibraryFilterCriteria.ComputeReadingStatus(new SeriesProgressSummary(id, 3, 3, DateTimeOffset.UtcNow, TotalPages: 90, ReadPages: 90, StartedChapters: 3)));
    }

    [Fact]
    public void LibraryFilterCriteria_ExtractDistinctTokens_DeduplicatesAndSortsNaturally()
    {
        IReadOnlyList<string> authors = LibraryFilterCriteria.ExtractDistinctTokens(["Bob, Alice", "alice", "Author 10; Author 2", null, ""]);
        Assert.Equal(["Alice", "Author 2", "Author 10", "Bob"], authors);
    }

    [Fact]
    public void PixivFilterCriteria_FiltersByArtistAndTag_AndExtractsDistinctOptions()
    {
        var items = new[]
        {
            new PixivSample(0, "Sunset", "ArtistA", ["landscape", "sky"], DateTimeOffset.UnixEpoch),
            new PixivSample(1, "Night", "ArtistB", ["portrait", "Sky"], DateTimeOffset.UnixEpoch),
            new PixivSample(2, "Dawn", "ArtistA", ["portrait"], DateTimeOffset.UnixEpoch)
        };

        Assert.Equal(["ArtistA", "ArtistB"], PixivFilterCriteria.ExtractDistinctAuthors(items.Select(i => i.Artist)));
        Assert.Equal(["landscape", "portrait", "sky"], PixivFilterCriteria.ExtractDistinctTags(items.Select(i => i.Tags)));

        var filter = new PixivFilterCriteria(Author: "artista", Tag: "PORTRAIT");
        Assert.True(filter.HasActiveFilters);
        Assert.Equal(["Dawn"], items.Where(i => filter.Matches(i.Artist, i.Tags)).Select(i => i.Title));

        Assert.False(PixivFilterCriteria.Empty.HasActiveFilters);
        Assert.Equal(3, items.Count(i => PixivFilterCriteria.Empty.Matches(i.Artist, i.Tags)));
    }

    [Fact]
    public void BrowseSortHelper_SortLibrary_SupportsTwoPartFieldAndDirection()
    {
        DateTimeOffset t1 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset t2 = new(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset t3 = new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);

        var items = new[]
        {
            new LibrarySample("Vol 10", "Vol 10", null, null, ReadingStatus.Unread, t1, null),
            new LibrarySample("Vol 2", "Vol 2", null, null, ReadingStatus.Reading, t3, t2),
            new LibrarySample("Vol 1", "Vol 1", null, null, ReadingStatus.Completed, t2, t3)
        };

        string[] titleAsc = BrowseSortHelper.SortLibrary(items, LibrarySortField.Title, SortDirection.Ascending, i => i.SortTitle, i => i.Title, i => i.CreatedAtUtc, i => i.LastReadAtUtc)
            .Select(i => i.Title).ToArray();
        Assert.Equal(["Vol 1", "Vol 2", "Vol 10"], titleAsc);

        string[] titleDesc = BrowseSortHelper.SortLibrary(items, LibrarySortField.Title, SortDirection.Descending, i => i.SortTitle, i => i.Title, i => i.CreatedAtUtc, i => i.LastReadAtUtc)
            .Select(i => i.Title).ToArray();
        Assert.Equal(["Vol 10", "Vol 2", "Vol 1"], titleDesc);

        string[] addedDesc = BrowseSortHelper.SortLibrary(items, LibrarySortField.RecentlyAdded, SortDirection.Descending, i => i.SortTitle, i => i.Title, i => i.CreatedAtUtc, i => i.LastReadAtUtc)
            .Select(i => i.Title).ToArray();
        Assert.Equal(["Vol 2", "Vol 1", "Vol 10"], addedDesc);

        string[] addedAsc = BrowseSortHelper.SortLibrary(items, LibrarySortField.RecentlyAdded, SortDirection.Ascending, i => i.SortTitle, i => i.Title, i => i.CreatedAtUtc, i => i.LastReadAtUtc)
            .Select(i => i.Title).ToArray();
        Assert.Equal(["Vol 10", "Vol 1", "Vol 2"], addedAsc);

        string[] readDesc = BrowseSortHelper.SortLibrary(items, LibrarySortField.RecentlyRead, SortDirection.Descending, i => i.SortTitle, i => i.Title, i => i.CreatedAtUtc, i => i.LastReadAtUtc)
            .Select(i => i.Title).ToArray();
        Assert.Equal(["Vol 1", "Vol 2", "Vol 10"], readDesc);

        string[] readAsc = BrowseSortHelper.SortLibrary(items, LibrarySortField.RecentlyRead, SortDirection.Ascending, i => i.SortTitle, i => i.Title, i => i.CreatedAtUtc, i => i.LastReadAtUtc)
            .Select(i => i.Title).ToArray();
        Assert.Equal(["Vol 2", "Vol 1", "Vol 10"], readAsc);
    }

    [Fact]
    public void BrowseSortHelper_SortPixiv_PreservesDefaultOrderAndSupportsAllFields()
    {
        DateTimeOffset t1 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset t2 = new(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset t3 = new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);

        var items = new[]
        {
            new PixivSample(0, "Zebra", "A", [], t2),
            new PixivSample(1, "Apple", "B", [], t3),
            new PixivSample(2, "Mango", "C", [], t1)
        };

        string[] defaultAsc = BrowseSortHelper.SortPixiv(items, PixivSortField.Default, SortDirection.Ascending, i => i.OriginalIndex, i => i.Title, i => i.AddedAtUtc)
            .Select(i => i.Title).ToArray();
        Assert.Equal(["Zebra", "Apple", "Mango"], defaultAsc);

        string[] defaultDesc = BrowseSortHelper.SortPixiv(items, PixivSortField.Default, SortDirection.Descending, i => i.OriginalIndex, i => i.Title, i => i.AddedAtUtc)
            .Select(i => i.Title).ToArray();
        Assert.Equal(["Mango", "Apple", "Zebra"], defaultDesc);

        string[] titleAsc = BrowseSortHelper.SortPixiv(items, PixivSortField.Title, SortDirection.Ascending, i => i.OriginalIndex, i => i.Title, i => i.AddedAtUtc)
            .Select(i => i.Title).ToArray();
        Assert.Equal(["Apple", "Mango", "Zebra"], titleAsc);

        string[] recentDesc = BrowseSortHelper.SortPixiv(items, PixivSortField.RecentlyAdded, SortDirection.Descending, i => i.OriginalIndex, i => i.Title, i => i.AddedAtUtc)
            .Select(i => i.Title).ToArray();
        Assert.Equal(["Apple", "Zebra", "Mango"], recentDesc);
    }
}
