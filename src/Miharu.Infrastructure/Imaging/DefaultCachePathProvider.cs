using Miharu.Infrastructure.Persistence;

namespace Miharu.Infrastructure.Imaging;

/// <summary>
/// Resolves cover cache storage paths aligned with <see cref="DefaultDatabasePathProvider"/>:
/// <c>%LocalAppData%\Miharu\cache\covers</c> (Installed) or <c>&lt;AppBase&gt;\data\cache\covers</c> (Portable).
/// </summary>
public sealed class DefaultCachePathProvider : ICachePathProvider
{
    private DefaultCachePathProvider(StorageMode mode, string coverCacheDirectory)
    {
        Mode = mode;
        CoverCacheDirectory = coverCacheDirectory;
    }

    /// <inheritdoc />
    public StorageMode Mode { get; }

    /// <inheritdoc />
    public string CoverCacheDirectory { get; }

    /// <summary>
    /// Creates a provider using an explicit storage mode (or auto-detecting portable mode via marker file).
    /// </summary>
    public static DefaultCachePathProvider Create(
        StorageMode? explicitMode = null,
        string? appBaseDirectory = null,
        string? localAppDataDirectory = null)
    {
        var baseDir = string.IsNullOrWhiteSpace(appBaseDirectory)
            ? AppContext.BaseDirectory
            : appBaseDirectory;

        var mode = explicitMode ?? DetectStorageMode(baseDir);
        if (mode == StorageMode.Portable)
        {
            return new DefaultCachePathProvider(
                StorageMode.Portable,
                Path.Combine(baseDir, "data", "cache", "covers"));
        }

        var localAppData = string.IsNullOrWhiteSpace(localAppDataDirectory)
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : localAppDataDirectory;

        return new DefaultCachePathProvider(
            StorageMode.Installed,
            Path.Combine(localAppData, "Miharu", "cache", "covers"));
    }

    /// <summary>
    /// Creates a provider pointing directly to a specified cover cache directory (useful for tests).
    /// </summary>
    public static DefaultCachePathProvider ForDirectory(string coverCacheDirectory, StorageMode mode = StorageMode.Portable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(coverCacheDirectory);
        return new DefaultCachePathProvider(mode, coverCacheDirectory);
    }

    private static StorageMode DetectStorageMode(string appBaseDirectory)
    {
        var markerPath = Path.Combine(appBaseDirectory, DefaultDatabasePathProvider.PortableMarkerFileName);
        return File.Exists(markerPath) ? StorageMode.Portable : StorageMode.Installed;
    }
}
