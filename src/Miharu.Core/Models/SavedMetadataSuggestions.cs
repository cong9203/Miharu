namespace Miharu.Core.Models;

/// <summary>
/// Distinct previously used metadata values across the local library for quick selection in Edit Metadata.
/// </summary>
public sealed record SavedMetadataSuggestions(
    IReadOnlyList<string> Tags,
    IReadOnlyList<int> Years,
    IReadOnlyList<string> Authors,
    IReadOnlyList<string> Characters,
    IReadOnlyList<string> SeriesNames)
{
    public static SavedMetadataSuggestions Empty { get; } = new([], [], [], [], []);
}
