using Miharu.Infrastructure.Persistence;

namespace Miharu.Infrastructure.Imaging;

/// <summary>
/// Resolves the directory where cached WebP cover thumbnails are stored.
/// </summary>
public interface ICachePathProvider
{
    /// <summary>
    /// Gets the active <see cref="StorageMode"/>.
    /// </summary>
    StorageMode Mode { get; }

    /// <summary>
    /// Gets the resolved cover thumbnail cache directory path.
    /// </summary>
    string CoverCacheDirectory { get; }
}
