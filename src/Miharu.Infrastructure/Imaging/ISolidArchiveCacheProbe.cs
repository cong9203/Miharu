using Miharu.Core.Models;

namespace Miharu.Infrastructure.Imaging;

/// <summary>
/// Allows the Reader thumbnail strip to avoid thrashing sequential solid <c>.cb7</c>/<c>.cbr</c>
/// archives by checking whether an entry is already resident in memory without advancing the stream.
/// </summary>
public interface ISolidArchiveCacheProbe
{
    /// <summary>
    /// Gets whether the underlying archive is a sequential solid archive.
    /// </summary>
    bool IsSequentialSolidArchive { get; }

    /// <summary>
    /// Attempts to open an already-extracted cached stream for <paramref name="page"/> without
    /// advancing or resetting the underlying sequential archive reader.
    /// </summary>
    bool TryOpenCachedPageStream(PageEntry page, out Stream? stream);
}
