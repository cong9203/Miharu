using Miharu.Core.Models;

namespace Miharu.Core.Abstractions;

/// <summary>
/// Provides ordered page discovery and stream access for a chapter regardless of storage backend.
/// </summary>
public interface IPageProvider
{
    /// <summary>
    /// Lists the ordered pages belonging to the given chapter.
    /// </summary>
    Task<IReadOnlyList<PageEntry>> GetPagesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens a readable stream for the specified page. Callers are responsible for disposing the returned stream.
    /// </summary>
    Task<Stream> OpenPageStreamAsync(PageEntry page, CancellationToken cancellationToken = default);
}
