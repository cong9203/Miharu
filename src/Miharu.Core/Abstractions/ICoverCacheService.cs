using Miharu.Core.Models;

namespace Miharu.Core.Abstractions;

/// <summary>
/// Generates, caches, and resolves series cover thumbnails alongside their adaptive dominant accent colors.
/// </summary>
public interface ICoverCacheService
{
    /// <summary>
    /// Computes the deterministic cache file path for the specified series cover thumbnail.
    /// </summary>
    string GetExpectedCoverPath(Guid seriesId);

    /// <summary>
    /// Returns cached cover metadata when available, or generates it from an explicit <c>cover.*</c> file
    /// in the series directory or page 0 of the first naturally-sorted chapter.
    /// </summary>
    Task<CoverMetadataResult?> GenerateOrGetCoverAsync(
        Series series,
        string? seriesDirectoryPath,
        IReadOnlyList<Chapter> chapters,
        bool forceRegenerate = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Generates and caches a cover thumbnail and extracts its dominant color directly from the supplied image stream.
    /// </summary>
    Task<CoverMetadataResult> GenerateCoverFromStreamAsync(
        Guid seriesId,
        Stream imageStream,
        CancellationToken cancellationToken = default);
}
