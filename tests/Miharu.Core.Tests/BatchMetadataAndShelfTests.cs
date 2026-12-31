using Miharu.Core.Models;

namespace Miharu.Core.Tests;

public sealed class BatchMetadataAndShelfTests
{
    [Fact]
    public void BatchMetadataMerger_PreservesUntouchedFieldsAndMarksUserEdited()
    {
        var now = DateTimeOffset.UtcNow;
        var series = new Series(
            Id: Guid.NewGuid(),
            LibraryRootId: Guid.NewGuid(),
            SourceType: SourceType.Local,
            ExternalId: "SeriesA",
            Title: "Original Title",
            SortTitle: "Original Title",
            Author: "Author One",
            Tags: "Action, Fantasy",
            CoverPath: null,
            DominantColorHex: null,
            IsFavorite: false,
            PreferredReadingMode: null,
            PreferredReadingDirection: null,
            CreatedAtUtc: now,
            UpdatedAtUtc: now,
            Year: 2021,
            Characters: "Alice",
            IsMetadataUserEdited: false,
            SeriesName: "Franchise A");

        var update = new BatchSeriesMetadataUpdate(
            ApplyTags: true,
            Tags: "fantasy, Mystery",
            TagsMode: BatchMultiValueMode.Merge);

        SeriesMetadataUpdate result = BatchMetadataMerger.Apply(series, update);

        Assert.Equal("Original Title", result.Title);
        Assert.Equal("Franchise A", result.SeriesName);
        Assert.Equal("Author One", result.Author);
        Assert.Equal(2021, result.Year);
        Assert.Equal("Alice", result.Characters);
        Assert.Equal("Action, Fantasy, Mystery", result.Tags);
        Assert.True(result.IsMetadataUserEdited);
    }

    [Fact]
    public void BatchMetadataMerger_ReplaceModeOverwritesOrClearsOptedInFields()
    {
        var now = DateTimeOffset.UtcNow;
        var series = new Series(
            Guid.NewGuid(), Guid.NewGuid(), SourceType.Local, "SeriesB", "Title B", "Title B",
            Author: "Author A, Author B",
            Tags: "OldTag1, OldTag2",
            CoverPath: null,
            DominantColorHex: null,
            IsFavorite: false,
            PreferredReadingMode: null,
            PreferredReadingDirection: null,
            CreatedAtUtc: now,
            UpdatedAtUtc: now,
            Year: 2020,
            Characters: "Bob",
            IsMetadataUserEdited: false,
            SeriesName: "Old Franchise");

        var update = new BatchSeriesMetadataUpdate(
            ApplySeriesName: true,
            SeriesName: "   ",
            ApplyAuthor: true,
            Author: "New Author",
            AuthorMode: BatchMultiValueMode.Replace,
            ApplyYear: true,
            Year: null,
            ApplyTags: true,
            Tags: "Sci-Fi, sci-fi, Drama",
            TagsMode: BatchMultiValueMode.Replace,
            ApplyCharacters: true,
            Characters: string.Empty,
            CharactersMode: BatchMultiValueMode.Replace);

        SeriesMetadataUpdate result = BatchMetadataMerger.Apply(series, update);

        Assert.Null(result.SeriesName);
        Assert.Equal("New Author", result.Author);
        Assert.Null(result.Year);
        Assert.Equal("Sci-Fi, Drama", result.Tags);
        Assert.Null(result.Characters);
        Assert.True(result.IsMetadataUserEdited);
    }

    [Fact]
    public void BatchSeriesMetadataUpdate_HasAnyFieldSelected_TracksOptInFlags()
    {
        Assert.False(new BatchSeriesMetadataUpdate().HasAnyFieldSelected);
        Assert.True(new BatchSeriesMetadataUpdate(ApplySeriesName: true).HasAnyFieldSelected);
        Assert.True(new BatchSeriesMetadataUpdate(ApplyAuthor: true).HasAnyFieldSelected);
        Assert.True(new BatchSeriesMetadataUpdate(ApplyYear: true).HasAnyFieldSelected);
        Assert.True(new BatchSeriesMetadataUpdate(ApplyTags: true).HasAnyFieldSelected);
        Assert.True(new BatchSeriesMetadataUpdate(ApplyCharacters: true).HasAnyFieldSelected);
    }

    [Theory]
    [InlineData("Flame", "Flame")]
    [InlineData("crown", "Crown")]
    [InlineData("LIGHTNING", "Lightning")]
    [InlineData("Archive", "Archive")]
    [InlineData("BookOpen", "BookOpen")]
    [InlineData("", Shelf.DefaultIconKey)]
    [InlineData(null, Shelf.DefaultIconKey)]
    [InlineData("UnknownIcon", Shelf.DefaultIconKey)]
    public void Shelf_NormalizeIconKey_ValidatesAndFallsBackToBookOpen(string? input, string expected)
    {
        Assert.Equal(expected, Shelf.NormalizeIconKey(input));
        Assert.Equal(4, Shelf.MaxCustomShelves);
        Assert.Equal(12, Shelf.AllowedIconKeys.Length);
    }
}
