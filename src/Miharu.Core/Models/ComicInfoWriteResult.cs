namespace Miharu.Core.Models;

/// <summary>
/// Describes a target series whose metadata should be written back to <c>ComicInfo.xml</c>.
/// </summary>
public sealed record ComicInfoWriteTarget(
    Series Series,
    string SeriesTargetPath,
    IReadOnlyList<Chapter> Chapters,
    string? LibraryRootPath = null);

/// <summary>
/// Outcome status for a single <c>ComicInfo.xml</c> write-back operation.
/// </summary>
public enum ComicInfoWriteItemStatus
{
    Updated = 0,
    SkippedUnsupportedFormat = 1,
    SkippedMissingPath = 2,
    Failed = 3
}

/// <summary>
/// Outcome for writing <c>ComicInfo.xml</c> for a single series or standalone archive.
/// </summary>
public sealed record ComicInfoWriteItemResult(
    Guid SeriesId,
    string SeriesTitle,
    ComicInfoWriteItemStatus Status,
    int FilesUpdated = 0,
    int FilesSkippedUnsupported = 0,
    int FilesFailed = 0,
    string? Message = null);

/// <summary>
/// Aggregated outcome across one or more series write-back operations.
/// </summary>
public sealed record ComicInfoBatchWriteResult(IReadOnlyList<ComicInfoWriteItemResult> Items)
{
    public int UpdatedCount => Items.Count(static i => i.Status == ComicInfoWriteItemStatus.Updated);

    public int SkippedUnsupportedCount => Items.Count(static i => i.Status == ComicInfoWriteItemStatus.SkippedUnsupportedFormat);

    public int SkippedMissingCount => Items.Count(static i => i.Status == ComicInfoWriteItemStatus.SkippedMissingPath);

    public int FailedCount => Items.Count(static i => i.Status == ComicInfoWriteItemStatus.Failed);

    public int TotalFilesSkippedUnsupported => Items.Sum(static i => i.FilesSkippedUnsupported);

    public int TotalFilesFailed => Items.Sum(static i => i.FilesFailed);

    public bool HasAnyFailure => FailedCount > 0 || TotalFilesFailed > 0;

    /// <summary>
    /// Formats a concise, user-facing non-fatal summary string.
    /// </summary>
    public string FormatSummary()
    {
        if (Items.Count == 0)
        {
            return "No items to write.";
        }

        int updated = UpdatedCount;
        int skippedUnsupported = Items.Sum(static i =>
            i.Status == ComicInfoWriteItemStatus.SkippedUnsupportedFormat
                ? Math.Max(1, i.FilesSkippedUnsupported)
                : i.FilesSkippedUnsupported);
        int skippedMissing = SkippedMissingCount;
        int failed = Items.Sum(static i =>
            i.Status == ComicInfoWriteItemStatus.Failed
                ? Math.Max(1, i.FilesFailed)
                : i.FilesFailed);

        var notes = new List<string>(3);
        if (skippedUnsupported > 0)
        {
            notes.Add($"{skippedUnsupported} skipped: unsupported format");
        }

        if (skippedMissing > 0)
        {
            notes.Add($"{skippedMissing} missing");
        }

        if (failed > 0)
        {
            notes.Add($"{failed} failed");
        }

        string baseText = updated == 1
            ? "Updated ComicInfo.xml for 1 item"
            : $"Updated ComicInfo.xml for {updated} items";

        if (updated == 0 && notes.Count > 0)
        {
            return $"ComicInfo.xml not written ({string.Join(", ", notes)}).";
        }

        return notes.Count == 0
            ? $"{baseText}."
            : $"{baseText} ({string.Join(", ", notes)}).";
    }
}
