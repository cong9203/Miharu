using Miharu.Core.Formatting;
using Miharu.Core.Models;

namespace Miharu.Core.Tests;

public sealed class MetadataFilterAndFormattingTests
{
    private static Series CreateSeries(
        string? author = null,
        string? seriesName = null,
        string? tags = null,
        string? characters = null)
    {
        var now = DateTimeOffset.UtcNow;
        return new Series(
            Id: Guid.NewGuid(),
            LibraryRootId: Guid.NewGuid(),
            SourceType: SourceType.Local,
            ExternalId: "test",
            Title: "Test",
            SortTitle: "Test",
            Author: author,
            Tags: tags,
            CoverPath: null,
            DominantColorHex: null,
            IsFavorite: false,
            PreferredReadingMode: null,
            PreferredReadingDirection: null,
            CreatedAtUtc: now,
            UpdatedAtUtc: now,
            Year: 2024,
            Characters: characters,
            IsMetadataUserEdited: false,
            SeriesName: seriesName);
    }

    [Fact]
    public void MetadataFilter_MatchesExactTagCaseInsensitively()
    {
        var series = CreateSeries(tags: "Action, Dark Fantasy, Seinen");

        Assert.True(new MetadataFilter(MetadataFilterKind.Tag, "dark fantasy").Matches(series));
        Assert.False(new MetadataFilter(MetadataFilterKind.Tag, "Fantasy").Matches(series));
    }

    [Fact]
    public void MetadataFilter_MatchesAuthorCharacterAndSeries()
    {
        var series = CreateSeries(
            author: "Kentaro Miura",
            seriesName: "Berserk",
            characters: "Guts, Casca, Griffith");

        Assert.True(new MetadataFilter(MetadataFilterKind.Author, "kentaro miura").Matches(series));
        Assert.False(new MetadataFilter(MetadataFilterKind.Author, "Miura").Matches(series));

        Assert.True(new MetadataFilter(MetadataFilterKind.Character, "Casca").Matches(series));
        Assert.False(new MetadataFilter(MetadataFilterKind.Character, "Puck").Matches(series));

        Assert.True(new MetadataFilter(MetadataFilterKind.Series, "BERSERK").Matches(series));
        Assert.False(new MetadataFilter(MetadataFilterKind.Series, "Berserk Deluxe").Matches(series));
    }

    [Theory]
    [InlineData(0, "0 KB")]
    [InlineData(512_000, "500.0 KB")]
    [InlineData(10_485_760, "10.0 MB")]
    [InlineData(2_147_483_648, "2.0 GB")]
    public void ByteSizeFormatter_FormatsExpectedUnits(long bytes, string expected)
    {
        Assert.Equal(expected, ByteSizeFormatter.Format(bytes));
    }
}
