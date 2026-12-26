using Microsoft.Data.Sqlite;

namespace Miharu.Infrastructure.Persistence;

/// <summary>
/// Creates and configures <see cref="SqliteConnection"/> instances with foreign keys enabled
/// and proper busy timeout settings.
/// </summary>
public sealed class SqliteConnectionFactory
{
    private readonly string _connectionString;

    public SqliteConnectionFactory(IDatabasePathProvider pathProvider, bool pooling = true)
    {
        ArgumentNullException.ThrowIfNull(pathProvider);

        DatabasePath = pathProvider.DatabasePath;
        IsInMemory = string.Equals(DatabasePath, ":memory:", StringComparison.OrdinalIgnoreCase);

        if (!IsInMemory)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(DatabasePath));
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = IsInMemory ? SqliteOpenMode.Memory : SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = pooling
        };

        _connectionString = builder.ToString();
    }

    public SqliteConnectionFactory(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        var parsed = new SqliteConnectionStringBuilder(connectionString)
        {
            ForeignKeys = true
        };

        DatabasePath = parsed.DataSource;
        IsInMemory = parsed.Mode == SqliteOpenMode.Memory ||
                     string.Equals(parsed.DataSource, ":memory:", StringComparison.OrdinalIgnoreCase);
        _connectionString = parsed.ToString();
    }

    /// <summary>
    /// Gets the resolved data source path.
    /// </summary>
    public string DatabasePath { get; }

    /// <summary>
    /// Gets a value indicating whether the target database is in-memory.
    /// </summary>
    public bool IsInMemory { get; }

    /// <summary>
    /// Gets the configured SQLite connection string.
    /// </summary>
    public string ConnectionString => _connectionString;

    /// <summary>
    /// Creates, opens, and configures a new <see cref="SqliteConnection"/>.
    /// </summary>
    public SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            connection.Open();
            ConfigureConnection(connection);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Opens and configures a new <see cref="SqliteConnection"/>.
    /// </summary>
    public Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(OpenConnection());
    }

    private void ConfigureConnection(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = IsInMemory
            ? "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;"
            : "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000; PRAGMA synchronous = NORMAL;";
        command.ExecuteNonQuery();
    }
}
