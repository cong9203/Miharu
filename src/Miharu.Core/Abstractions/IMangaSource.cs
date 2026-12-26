using Miharu.Core.Models;

namespace Miharu.Core.Abstractions;

/// <summary>
/// Represents a manga content source (local filesystem, online connector, or self-hosted server).
/// </summary>
public interface IMangaSource
{
    /// <summary>
    /// Gets the source category implemented by this provider.
    /// </summary>
    SourceType SourceType { get; }

    /// <summary>
    /// Gets a human-readable identifier for this source instance.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Creates an <see cref="IPageProvider"/> capable of enumerating and streaming pages for the specified chapter.
    /// </summary>
    IPageProvider CreatePageProvider(Chapter chapter);
}
