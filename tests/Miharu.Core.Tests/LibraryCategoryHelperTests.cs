using Miharu.Core.Library;

namespace Miharu.Core.Tests;

public sealed class LibraryCategoryHelperTests
{
    [Fact]
    public void ExtractCategoryFolder_NestedSeriesFolder_ReturnsTopLevelSubFolder()
    {
        string root = Path.Combine(Path.GetTempPath(), "MiharuLib");
        string seriesPath = Path.Combine(root, "Action", "One Piece");

        string? category = LibraryCategoryHelper.ExtractCategoryFolder(root + Path.DirectorySeparatorChar, seriesPath);

        Assert.Equal("Action", category);
    }

    [Fact]
    public void ExtractCategoryFolder_SingleFileArchiveInSubFolder_ReturnsTopLevelSubFolder()
    {
        string root = Path.Combine(Path.GetTempPath(), "MiharuLib");
        string archivePath = Path.Combine(root, "Oneshot", "ShortStory.cbz");

        string? category = LibraryCategoryHelper.ExtractCategoryFolder(root, archivePath);

        Assert.Equal("Oneshot", category);
    }

    [Fact]
    public void ExtractCategoryFolder_DirectSeriesUnderRoot_ReturnsNull()
    {
        string root = Path.Combine(Path.GetTempPath(), "MiharuLib");
        string seriesPath = Path.Combine(root, "Berserk");

        string? category = LibraryCategoryHelper.ExtractCategoryFolder(root, seriesPath);

        Assert.Null(category);
    }

    [Theory]
    [InlineData("Action/One Piece", "Action")]
    [InlineData("Romance/Kaguya-sama/Extra", "Romance")]
    [InlineData("StandaloneSeries", null)]
    [InlineData("", null)]
    public void ExtractCategoryFolder_RelativeExternalId_ExtractsExpectedCategory(string externalId, string? expected)
    {
        string? category = LibraryCategoryHelper.ExtractCategoryFolder(rootPath: null, externalId);

        Assert.Equal(expected, category);
    }

    [Fact]
    public void ComputeVisibilityState_InitialWithSubFolders_ShowsOnlyFolderGrid()
    {
        LibraryVisibilityState state = LibraryCategoryHelper.ComputeVisibilityState(
            hasAnySeries: true,
            categoryCount: 3, // "All Series" + 2 real subfolders
            selectedCategoryFolder: null,
            searchQuery: string.Empty,
            isEmptySearch: false);

        Assert.True(state.HasCategoryFolders);
        Assert.True(state.IsShowingFolderGrid);
        Assert.False(state.IsShowingSeriesGrid);
        Assert.False(state.IsShowingBackToFolders);
    }

    [Fact]
    public void ComputeVisibilityState_SelectingSubFolderAndBackToFolders_TogglesCleanly()
    {
        // Select a specific subfolder.
        LibraryVisibilityState selectedState = LibraryCategoryHelper.ComputeVisibilityState(
            hasAnySeries: true,
            categoryCount: 3,
            selectedCategoryFolder: "Action",
            searchQuery: string.Empty,
            isEmptySearch: false);

        Assert.False(selectedState.IsShowingFolderGrid);
        Assert.True(selectedState.IsShowingSeriesGrid);
        Assert.True(selectedState.IsShowingBackToFolders);

        Assert.True(LibraryCategoryHelper.MatchesCategory("Action", "Action", string.Empty));
        Assert.False(LibraryCategoryHelper.MatchesCategory("Romance", "Action", string.Empty));
        Assert.False(LibraryCategoryHelper.MatchesCategory(null, "Action", string.Empty));

        // Select "All Series".
        LibraryVisibilityState allSeriesState = LibraryCategoryHelper.ComputeVisibilityState(
            hasAnySeries: true,
            categoryCount: 3,
            selectedCategoryFolder: LibraryCategoryHelper.AllSeriesCategoryKey,
            searchQuery: string.Empty,
            isEmptySearch: false);

        Assert.False(allSeriesState.IsShowingFolderGrid);
        Assert.True(allSeriesState.IsShowingSeriesGrid);
        Assert.True(allSeriesState.IsShowingBackToFolders);
        Assert.True(LibraryCategoryHelper.MatchesCategory("Romance", LibraryCategoryHelper.AllSeriesCategoryKey, string.Empty));
        Assert.True(LibraryCategoryHelper.MatchesCategory(null, LibraryCategoryHelper.AllSeriesCategoryKey, string.Empty));

        // Back to Folders (SelectedCategoryFolder = null).
        LibraryVisibilityState backState = LibraryCategoryHelper.ComputeVisibilityState(
            hasAnySeries: true,
            categoryCount: 3,
            selectedCategoryFolder: null,
            searchQuery: string.Empty,
            isEmptySearch: false);

        Assert.True(backState.IsShowingFolderGrid);
        Assert.False(backState.IsShowingSeriesGrid);
        Assert.False(backState.IsShowingBackToFolders);
    }

    [Fact]
    public void ComputeVisibilityState_ActiveSearch_OverridesFolderGridAndHidesBackToFolders()
    {
        LibraryVisibilityState searchState = LibraryCategoryHelper.ComputeVisibilityState(
            hasAnySeries: true,
            categoryCount: 3,
            selectedCategoryFolder: null,
            searchQuery: "piece",
            isEmptySearch: false);

        Assert.False(searchState.IsShowingFolderGrid);
        Assert.True(searchState.IsShowingSeriesGrid);
        Assert.False(searchState.IsShowingBackToFolders);
        Assert.True(LibraryCategoryHelper.MatchesCategory("Romance", "Action", "piece"));
    }

    [Fact]
    public void ComputeVisibilityState_FlatLibraryWithoutSubFolders_ShowsSeriesGridDirectly()
    {
        LibraryVisibilityState flatState = LibraryCategoryHelper.ComputeVisibilityState(
            hasAnySeries: true,
            categoryCount: 0,
            selectedCategoryFolder: null,
            searchQuery: string.Empty,
            isEmptySearch: false);

        Assert.False(flatState.HasCategoryFolders);
        Assert.False(flatState.IsShowingFolderGrid);
        Assert.True(flatState.IsShowingSeriesGrid);
        Assert.False(flatState.IsShowingBackToFolders);
    }
}
