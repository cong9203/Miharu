namespace Miharu.Core.Models;

/// <summary>
/// Holds the cached cover thumbnail path and extracted adaptive dominant color for a series.
/// </summary>
public sealed record CoverMetadataResult(
    string CoverPath,
    string DominantColorHex);
