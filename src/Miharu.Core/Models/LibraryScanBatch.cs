namespace Miharu.Core.Models;

/// <summary>
/// Atomic batch of local library scan mutations applied within a single repository transaction.
/// </summary>
public sealed record LibraryScanBatch(
    IReadOnlyList<Series> SeriesToUpsert,
    IReadOnlyList<Chapter> ChaptersToUpsert,
    IReadOnlyList<Guid> ChapterIdsToDelete,
    IReadOnlyList<Guid> SeriesIdsToDelete)
{
    /// <summary>
    /// Gets a value indicating whether this batch contains no pending database mutations.
    /// </summary>
    public bool IsEmpty =>
        SeriesToUpsert.Count == 0 &&
        ChaptersToUpsert.Count == 0 &&
        ChapterIdsToDelete.Count == 0 &&
        SeriesIdsToDelete.Count == 0;
}
