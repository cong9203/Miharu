namespace Miharu.Core.Library;

/// <summary>
/// Computed visibility flags for the folder-first Library browsing state machine.
/// </summary>
public readonly record struct LibraryVisibilityState(
    bool HasCategoryFolders,
    bool IsShowingFolderGrid,
    bool IsShowingSeriesGrid,
    bool IsShowingBackToFolders);

/// <summary>
/// Pure path-segment category extraction and folder/series visibility helpers
/// shared by Library presentation logic and unit tests.
/// </summary>
public static class LibraryCategoryHelper
{
    /// <summary>
    /// Sentinel key representing the built-in "All Series" category card.
    /// </summary>
    public const string AllSeriesCategoryKey = "__ALL_SERIES__";

    /// <summary>
    /// Extracts the top-level subfolder category (<c>segments[0]</c>) from a series path or relative <c>ExternalId</c>
    /// relative to <paramref name="rootPath"/>. Returns <see langword="null"/> when the series sits directly
    /// under the library root (<c>segments.Length &lt;= 1</c>).
    /// </summary>
    public static string? ExtractCategoryFolder(string? rootPath, string? seriesPathOrExternalId)
    {
        if (string.IsNullOrWhiteSpace(seriesPathOrExternalId))
        {
            return null;
        }

        string candidate = seriesPathOrExternalId.Trim();
        string relativePath = candidate;

        if (Path.IsPathRooted(candidate) && !string.IsNullOrWhiteSpace(rootPath))
        {
            string normalizedRoot = Path.GetFullPath(rootPath.Trim())
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normalizedSeries = Path.GetFullPath(candidate)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            relativePath = Path.GetRelativePath(normalizedRoot, normalizedSeries);
        }

        string[] segments = relativePath
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, '/', '\\'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static s => s is not "." and not "..")
            .ToArray();

        return segments.Length >= 2 ? segments[0] : null;
    }

    /// <summary>
    /// Evaluates the explicit folder-first Library visibility state machine.
    /// </summary>
    public static LibraryVisibilityState ComputeVisibilityState(
        bool hasAnySeries,
        int categoryCount,
        string? selectedCategoryFolder,
        string? searchQuery,
        bool isEmptySearch)
    {
        bool hasCategoryFolders = categoryCount > 1;
        bool isSearching = !string.IsNullOrWhiteSpace(searchQuery);
        bool hasSelectedCategory = !string.IsNullOrEmpty(selectedCategoryFolder);

        bool isShowingFolderGrid = hasAnySeries && hasCategoryFolders && !hasSelectedCategory && !isSearching;
        bool isShowingSeriesGrid = hasAnySeries && !isShowingFolderGrid && !isEmptySearch;
        bool isShowingBackToFolders = hasCategoryFolders && hasSelectedCategory && !isSearching;

        return new LibraryVisibilityState(
            HasCategoryFolders: hasCategoryFolders,
            IsShowingFolderGrid: isShowingFolderGrid,
            IsShowingSeriesGrid: isShowingSeriesGrid,
            IsShowingBackToFolders: isShowingBackToFolders);
    }

    /// <summary>
    /// Returns whether a series belonging to <paramref name="seriesCategoryFolder"/> should be included
    /// for the active <paramref name="selectedCategoryFolder"/> and <paramref name="searchQuery"/>.
    /// </summary>
    public static bool MatchesCategory(
        string? seriesCategoryFolder,
        string? selectedCategoryFolder,
        string? searchQuery)
    {
        if (!string.IsNullOrWhiteSpace(searchQuery))
        {
            return true;
        }

        if (string.IsNullOrEmpty(selectedCategoryFolder) ||
            string.Equals(selectedCategoryFolder, AllSeriesCategoryKey, StringComparison.Ordinal))
        {
            return true;
        }

        return string.Equals(seriesCategoryFolder, selectedCategoryFolder, StringComparison.OrdinalIgnoreCase);
    }
}
