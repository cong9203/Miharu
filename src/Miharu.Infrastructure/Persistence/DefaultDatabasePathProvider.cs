namespace Miharu.Infrastructure.Persistence;

/// <summary>
/// Resolves the SQLite database location for Installed mode (<c>%LocalAppData%\Miharu</c>),
/// Portable mode (<c>&lt;AppBase&gt;\data</c>), or an explicit override path.
/// </summary>
public sealed class DefaultDatabasePathProvider : IDatabasePathProvider
{
    public const string DatabaseFileName = "miharu.db";
    public const string PortableMarkerFileName = "portable";

    private DefaultDatabasePathProvider(StorageMode mode, string databasePath)
    {
        Mode = mode;
        DatabasePath = databasePath;
    }

    /// <inheritdoc />
    public StorageMode Mode { get; }

    /// <inheritdoc />
    public string DatabasePath { get; }

    /// <summary>
    /// Creates a provider using an explicit storage mode and optional base directory override.
    /// </summary>
    public static DefaultDatabasePathProvider Create(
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
            return new DefaultDatabasePathProvider(
                StorageMode.Portable,
                Path.Combine(baseDir, "data", DatabaseFileName));
        }

        var localAppData = string.IsNullOrWhiteSpace(localAppDataDirectory)
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : localAppDataDirectory;

        return new DefaultDatabasePathProvider(
            StorageMode.Installed,
            Path.Combine(localAppData, "Miharu", DatabaseFileName));
    }

    /// <summary>
    /// Creates a provider pointing directly to a specified database file path (useful for tests).
    /// </summary>
    public static DefaultDatabasePathProvider ForPath(string databasePath, StorageMode mode = StorageMode.Portable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        return new DefaultDatabasePathProvider(mode, databasePath);
    }

    private static StorageMode DetectStorageMode(string appBaseDirectory)
    {
        var markerPath = Path.Combine(appBaseDirectory, PortableMarkerFileName);
        return File.Exists(markerPath) ? StorageMode.Portable : StorageMode.Installed;
    }
}
