using Miharu.Core.Models;

namespace Miharu.Core.Abstractions;

/// <summary>
/// Writes editable series metadata back to <c>ComicInfo.xml</c> atomically while preserving
/// unknown existing XML elements.
/// </summary>
public interface IComicInfoWriter
{
    /// <summary>
    /// Writes <c>ComicInfo.xml</c> for each target series (dedicated series folder directly,
    /// or sibling atomic archive rewrite for standalone <c>.cbz</c>/<c>.zip</c> files).
    /// </summary>
    Task<ComicInfoBatchWriteResult> WriteSeriesMetadataAsync(
        IReadOnlyList<ComicInfoWriteTarget> targets,
        CancellationToken cancellationToken = default);
}
