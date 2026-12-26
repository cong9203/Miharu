namespace Miharu.Infrastructure.Persistence;

/// <summary>
/// Controls where Miharu stores its SQLite database file on disk.
/// </summary>
public enum StorageMode
{
    /// <summary>
    /// Stores the database under <c>%LocalAppData%\Miharu</c>.
    /// </summary>
    Installed = 0,

    /// <summary>
    /// Stores the database under a <c>data</c> folder adjacent to the application executable.
    /// </summary>
    Portable = 1
}
