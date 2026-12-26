namespace Miharu.Infrastructure.Persistence;

/// <summary>
/// Resolves the SQLite database file path for the current application storage mode.
/// </summary>
public interface IDatabasePathProvider
{
    /// <summary>
    /// Gets the active <see cref="StorageMode"/>.
    /// </summary>
    StorageMode Mode { get; }

    /// <summary>
    /// Gets the resolved SQLite database path (or <c>:memory:</c> for isolated tests).
    /// </summary>
    string DatabasePath { get; }
}
