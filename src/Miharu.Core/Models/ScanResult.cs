namespace Miharu.Core.Models;

/// <summary>
/// Summarizes the changes and non-fatal warnings produced by a library scan operation.
/// </summary>
public sealed record ScanResult(
    Guid LibraryRootId,
    int SeriesAdded,
    int SeriesUpdated,
    int SeriesRemoved,
    int ChaptersAdded,
    int ChaptersUpdated,
    int ChaptersRemoved,
    int ChaptersUnchanged,
    TimeSpan Duration,
    IReadOnlyList<string> Warnings);
