using Microsoft.Data.Sqlite;

namespace Miharu.Infrastructure.Persistence;

/// <summary>
/// Performs WAL-safe online SQLite database backup export and validated restore operations.
/// </summary>
public sealed class SqliteDatabaseBackupService
{
    private static readonly string[] RequiredTables = ["LibraryRoots", "Series", "Chapters"];

    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly SqliteDatabaseInitializer _databaseInitializer;

    public SqliteDatabaseBackupService(
        SqliteConnectionFactory connectionFactory,
        SqliteDatabaseInitializer databaseInitializer)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(databaseInitializer);

        _connectionFactory = connectionFactory;
        _databaseInitializer = databaseInitializer;
    }

    /// <summary>
    /// Exports a consistent, standalone SQLite backup of the active database to <paramref name="destinationPath"/>
    /// using SQLite's native online backup API (<see cref="SqliteConnection.BackupDatabase(SqliteConnection)"/>).
    /// </summary>
    public async Task ExportBackupAsync(string destinationPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        cancellationToken.ThrowIfCancellationRequested();

        string fullDestination = Path.GetFullPath(destinationPath);
        string? directory = Path.GetDirectoryName(fullDestination);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = $"{fullDestination}.{Guid.NewGuid():N}.tmp";
        var destBuilder = new SqliteConnectionStringBuilder
        {
            DataSource = tempPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        };

        try
        {
            await using (SqliteConnection source = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false))
            await using (var destination = new SqliteConnection(destBuilder.ToString()))
            {
                await destination.OpenAsync(cancellationToken).ConfigureAwait(false);
                source.BackupDatabase(destination);
            }

            SqliteConnection.ClearAllPools();
            File.Move(tempPath, fullDestination, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    /// <summary>
    /// Validates <paramref name="sourcePath"/> as a readable Miharu SQLite backup and atomically restores it
    /// into the active database, then ensures schema migrations and WAL mode are up to date.
    /// </summary>
    public async Task RestoreBackupAsync(string sourcePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        cancellationToken.ThrowIfCancellationRequested();

        string fullSource = Path.GetFullPath(sourcePath);
        if (!File.Exists(fullSource))
        {
            throw new FileNotFoundException("Backup file was not found.", fullSource);
        }

        if (!_connectionFactory.IsInMemory &&
            string.Equals(fullSource, Path.GetFullPath(_connectionFactory.DatabasePath), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Cannot restore the active database file onto itself.");
        }

        var sourceBuilder = new SqliteConnectionStringBuilder
        {
            DataSource = fullSource,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        };

        await using (var source = new SqliteConnection(sourceBuilder.ToString()))
        {
            await source.OpenAsync(cancellationToken).ConfigureAwait(false);
            ValidateBackupDatabase(source);

            await using SqliteConnection destination = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            source.BackupDatabase(destination);
        }

        SqliteConnection.ClearAllPools();
        await _databaseInitializer.InitializeAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void ValidateBackupDatabase(SqliteConnection connection)
    {
        using (SqliteCommand checkCmd = connection.CreateCommand())
        {
            checkCmd.CommandText = "PRAGMA quick_check;";
            string? checkResult = checkCmd.ExecuteScalar() as string;
            if (!string.Equals(checkResult, "ok", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Selected file failed SQLite integrity check ({checkResult ?? "unknown"}).");
            }
        }

        var existingTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (SqliteCommand tablesCmd = connection.CreateCommand())
        {
            tablesCmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
            using SqliteDataReader reader = tablesCmd.ExecuteReader();
            while (reader.Read())
            {
                if (!reader.IsDBNull(0))
                {
                    existingTables.Add(reader.GetString(0));
                }
            }
        }

        foreach (string required in RequiredTables)
        {
            if (!existingTables.Contains(required))
            {
                throw new InvalidDataException(
                    $"Selected SQLite file is not a valid Miharu backup (missing table '{required}').");
            }
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup failure.
        }
    }
}
