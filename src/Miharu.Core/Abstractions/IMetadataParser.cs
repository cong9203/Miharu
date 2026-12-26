using Miharu.Core.Models;

namespace Miharu.Core.Abstractions;

/// <summary>
/// Parses structured comic metadata from a stream (for example, <c>ComicInfo.xml</c>).
/// </summary>
public interface IMetadataParser
{
    /// <summary>
    /// Parses metadata from the provided stream, returning <see langword="null"/> if the payload is empty or malformed.
    /// </summary>
    ComicInfoMetadata? Parse(Stream stream);
}
