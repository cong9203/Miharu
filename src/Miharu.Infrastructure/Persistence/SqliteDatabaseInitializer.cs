using System.Data.Common;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Miharu.Infrastructure.Persistence;

/// <summary>
/// Configures WAL mode (for file-backed databases) and executes versioned SQLite schema migrations.
/// </summary>
public sealed class SqliteDatabaseInitializer
{
    private readonly SqliteConnectionFactory _connectionFactory;

    private static readonly IReadOnlyList<SchemaMigration> Migrations =
    [
        new(
            Version: 1,
            Name: "v001_InitialSchema",
            Sql: """
                CREATE TABLE IF NOT EXISTS LibraryRoots (
                    Id TEXT PRIMARY KEY,
                    Name TEXT NOT NULL,
                    Path TEXT NOT NULL UNIQUE,
                    SourceType INTEGER NOT NULL,
                    CreatedAtUtc TEXT NOT NULL,
                    LastScannedAtUtc TEXT NULL
                );

                CREATE TABLE IF NOT EXISTS Series (
                    Id TEXT PRIMARY KEY,
                    LibraryRootId TEXT NOT NULL,
                    SourceType INTEGER NOT NULL,
                    ExternalId TEXT NOT NULL,
                    Title TEXT NOT NULL,
                    SortTitle TEXT NOT NULL,
                    Summary TEXT NULL,
                    Writer TEXT NULL,
                    Penciller TEXT NULL,
                    Tags TEXT NULL,
                    CoverPath TEXT NULL,
                    DominantColorHex TEXT NULL,
                    IsFavorite INTEGER NOT NULL DEFAULT 0,
                    PreferredReadingMode INTEGER NULL,
                    PreferredReadingDirection INTEGER NULL,
                    CreatedAtUtc TEXT NOT NULL,
                    UpdatedAtUtc TEXT NOT NULL,
                    UNIQUE (LibraryRootId, ExternalId),
                    FOREIGN KEY (LibraryRootId) REFERENCES LibraryRoots(Id) ON DELETE CASCADE
                );

                CREATE TABLE IF NOT EXISTS Chapters (
                    Id TEXT PRIMARY KEY,
                    SeriesId TEXT NOT NULL,
                    SourceType INTEGER NOT NULL,
                    ExternalId TEXT NOT NULL,
                    Title TEXT NOT NULL,
                    VolumeName TEXT NULL,
                    VolumeNumber REAL NULL,
                    ChapterNumber REAL NULL,
                    SortKey TEXT NOT NULL,
                    StorageType INTEGER NOT NULL,
                    SourcePath TEXT NOT NULL,
                    PageCount INTEGER NOT NULL,
                    FileSizeBytes INTEGER NOT NULL,
                    FileModifiedAtUtc TEXT NOT NULL,
                    Summary TEXT NULL,
                    Writer TEXT NULL,
                    Penciller TEXT NULL,
                    Tags TEXT NULL,
                    CreatedAtUtc TEXT NOT NULL,
                    UpdatedAtUtc TEXT NOT NULL,
                    UNIQUE (SeriesId, ExternalId),
                    FOREIGN KEY (SeriesId) REFERENCES Series(Id) ON DELETE CASCADE
                );

                CREATE TABLE IF NOT EXISTS ReadingProgress (
                    ChapterId TEXT PRIMARY KEY,
                    SeriesId TEXT NOT NULL,
                    CurrentPageIndex INTEGER NOT NULL,
                    TotalPages INTEGER NOT NULL,
                    IsCompleted INTEGER NOT NULL DEFAULT 0,
                    ReadingMode INTEGER NOT NULL,
                    ReadingDirection INTEGER NOT NULL,
                    LastReadAtUtc TEXT NOT NULL,
                    FOREIGN KEY (ChapterId) REFERENCES Chapters(Id) ON DELETE CASCADE,
                    FOREIGN KEY (SeriesId) REFERENCES Series(Id) ON DELETE CASCADE
                );

                CREATE INDEX IF NOT EXISTS IX_Series_LibraryRootId ON Series(LibraryRootId);
                CREATE INDEX IF NOT EXISTS IX_Series_IsFavorite ON Series(IsFavorite);
                CREATE INDEX IF NOT EXISTS IX_Chapters_SeriesId ON Chapters(SeriesId);
                CREATE INDEX IF NOT EXISTS IX_ReadingProgress_SeriesId ON ReadingProgress(SeriesId);
                CREATE INDEX IF NOT EXISTS IX_ReadingProgress_LastReadAtUtc ON ReadingProgress(LastReadAtUtc DESC);
                """),
        new(
            Version: 2,
            Name: "v002_SeriesMetadataFields",
            Sql: string.Empty,
            CustomApplyAsync: ApplySeriesMetadataFieldsMigrationAsync),
        new(
            Version: 3,
            Name: "v003_MetadataOverhaul",
            Sql: string.Empty,
            CustomApplyAsync: ApplyMetadataOverhaulMigrationAsync),
        new(
            Version: 4,
            Name: "v004_PixivOnlineStorage",
            Sql: """
                CREATE TABLE IF NOT EXISTS PixivSavedArtworks (
                    ArtworkId INTEGER PRIMARY KEY,
                    Title TEXT NOT NULL,
                    ArtistId INTEGER NOT NULL,
                    ArtistName TEXT NOT NULL,
                    ThumbnailUrl TEXT NOT NULL,
                    PageCount INTEGER NOT NULL,
                    XRestrict INTEGER NOT NULL DEFAULT 0,
                    SavedAtUtc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS PixivSavedArtists (
                    ArtistId INTEGER PRIMARY KEY,
                    Name TEXT NOT NULL,
                    Account TEXT NOT NULL,
                    AvatarUrl TEXT NULL,
                    SavedAtUtc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS PixivFavoriteTags (
                    TagName TEXT PRIMARY KEY COLLATE NOCASE,
                    TranslatedName TEXT NULL,
                    AddedAtUtc TEXT NOT NULL
                );

                CREATE INDEX IF NOT EXISTS IX_PixivSavedArtworks_SavedAtUtc ON PixivSavedArtworks(SavedAtUtc DESC);
                CREATE INDEX IF NOT EXISTS IX_PixivSavedArtists_SavedAtUtc ON PixivSavedArtists(SavedAtUtc DESC);
                CREATE INDEX IF NOT EXISTS IX_PixivFavoriteTags_AddedAtUtc ON PixivFavoriteTags(AddedAtUtc DESC);
                """),
        new(
            Version: 5,
            Name: "v005_CustomShelves",
            Sql: """
                CREATE TABLE IF NOT EXISTS Shelves (
                    Id TEXT PRIMARY KEY,
                    Name TEXT NOT NULL,
                    SortOrder INTEGER NOT NULL,
                    CreatedAt TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS ShelfSeries (
                    ShelfId TEXT NOT NULL,
                    SeriesId TEXT NOT NULL,
                    AddedAt TEXT NOT NULL,
                    PRIMARY KEY (ShelfId, SeriesId),
                    FOREIGN KEY (ShelfId) REFERENCES Shelves(Id) ON DELETE CASCADE,
                    FOREIGN KEY (SeriesId) REFERENCES Series(Id) ON DELETE CASCADE
                );

                CREATE INDEX IF NOT EXISTS IX_Shelves_SortOrder ON Shelves(SortOrder ASC, CreatedAt ASC);
                CREATE INDEX IF NOT EXISTS IX_ShelfSeries_SeriesId ON ShelfSeries(SeriesId);
                """),
        new(
            Version: 6,
            Name: "v006_ReaderItemSettings",
            Sql: """
                CREATE TABLE IF NOT EXISTS ReaderItemSettings (
                    SourceKind INTEGER NOT NULL,
                    ItemKey TEXT NOT NULL,
                    ReadingMode INTEGER NOT NULL,
                    ReadingDirection INTEGER NOT NULL,
                    FitMode INTEGER NOT NULL,
                    OffsetFirstPage INTEGER NOT NULL DEFAULT 1,
                    AutoCropWhiteMargins INTEGER NOT NULL DEFAULT 0,
                    IsGrayscale INTEGER NOT NULL DEFAULT 0,
                    Brightness REAL NOT NULL DEFAULT 0,
                    Saturation REAL NOT NULL DEFAULT 0,
                    Contrast REAL NOT NULL DEFAULT 0,
                    Sepia REAL NOT NULL DEFAULT 0,
                    Hue REAL NOT NULL DEFAULT 0,
                    UpdatedAtUtc TEXT NOT NULL,
                    PRIMARY KEY (SourceKind, ItemKey)
                );

                CREATE TABLE IF NOT EXISTS ReaderLastReadState (
                    Id INTEGER PRIMARY KEY CHECK (Id = 1),
                    SourceType INTEGER NOT NULL,
                    ItemKey TEXT NOT NULL,
                    ChapterKey TEXT NULL,
                    PageIndex INTEGER NOT NULL DEFAULT 0,
                    UpdatedAtUtc TEXT NOT NULL
                );
                """),
        new(
            Version: 7,
            Name: "v007_DownloaderQueue",
            Sql: """
                CREATE TABLE IF NOT EXISTS DownloadJobs (
                    Id TEXT PRIMARY KEY,
                    SourceKind INTEGER NOT NULL,
                    SourceUrl TEXT NOT NULL,
                    Title TEXT NOT NULL,
                    Artist TEXT NULL,
                    TagsJson TEXT NULL,
                    ThumbnailPath TEXT NULL,
                    WorkingDirectory TEXT NOT NULL,
                    OutputPath TEXT NULL,
                    Status INTEGER NOT NULL,
                    TotalPages INTEGER NOT NULL DEFAULT 0,
                    CompletedPages INTEGER NOT NULL DEFAULT 0,
                    DownloadedBytes INTEGER NOT NULL DEFAULT 0,
                    ErrorMessage TEXT NULL,
                    ExternalItemId TEXT NULL,
                    ChapterLabel TEXT NULL,
                    SiteName TEXT NULL,
                    Summary TEXT NULL,
                    CreatedAtUtc TEXT NOT NULL,
                    UpdatedAtUtc TEXT NOT NULL,
                    CompletedAtUtc TEXT NULL
                );

                CREATE INDEX IF NOT EXISTS IX_DownloadJobs_Status ON DownloadJobs(Status);
                CREATE INDEX IF NOT EXISTS IX_DownloadJobs_CreatedAtUtc ON DownloadJobs(CreatedAtUtc DESC);
                """),
        new(
            Version: 8,
            Name: "v008_MangaDexOnlineStorage",
            Sql: """
                CREATE TABLE IF NOT EXISTS MangaDexSavedManga (
                    MangaId TEXT PRIMARY KEY,
                    Title TEXT NOT NULL,
                    Author TEXT NULL,
                    Artist TEXT NULL,
                    CoverFileName TEXT NULL,
                    CoverUrl TEXT NULL,
                    Status TEXT NULL,
                    ContentRating TEXT NULL,
                    Year INTEGER NULL,
                    Description TEXT NULL,
                    SavedAtUtc TEXT NOT NULL,
                    LastCheckedAtUtc TEXT NULL,
                    LatestChapterId TEXT NULL,
                    LatestChapterNumber TEXT NULL,
                    LatestChapterTitle TEXT NULL,
                    LatestChapterPublishAtUtc TEXT NULL,
                    UnreadCount INTEGER NOT NULL DEFAULT 0
                );

                CREATE INDEX IF NOT EXISTS IX_MangaDexSavedManga_SavedAtUtc
                    ON MangaDexSavedManga(SavedAtUtc DESC);

                CREATE TABLE IF NOT EXISTS MangaDexReadingProgress (
                    MangaId TEXT NOT NULL,
                    ChapterId TEXT NOT NULL,
                    LastPageIndex INTEGER NOT NULL DEFAULT 0,
                    TotalPages INTEGER NOT NULL DEFAULT 0,
                    IsCompleted INTEGER NOT NULL DEFAULT 0,
                    UpdatedAtUtc TEXT NOT NULL,
                    PRIMARY KEY (MangaId, ChapterId)
                );

                CREATE INDEX IF NOT EXISTS IX_MangaDexReadingProgress_MangaUpdated
                    ON MangaDexReadingProgress(MangaId, UpdatedAtUtc DESC);

                CREATE TABLE IF NOT EXISTS MangaDexUpdateFeed (
                    ChapterId TEXT PRIMARY KEY,
                    MangaId TEXT NOT NULL,
                    MangaTitle TEXT NOT NULL,
                    MangaCoverUrl TEXT NULL,
                    Volume TEXT NULL,
                    ChapterNumber TEXT NULL,
                    ChapterTitle TEXT NULL,
                    TranslatedLanguage TEXT NOT NULL,
                    ScanlationGroup TEXT NULL,
                    PageCount INTEGER NOT NULL DEFAULT 0,
                    ExternalUrl TEXT NULL,
                    PublishAtUtc TEXT NOT NULL,
                    CheckedAtUtc TEXT NOT NULL
                );

                CREATE INDEX IF NOT EXISTS IX_MangaDexUpdateFeed_PublishAtUtc
                    ON MangaDexUpdateFeed(PublishAtUtc DESC);
                CREATE INDEX IF NOT EXISTS IX_MangaDexUpdateFeed_MangaId
                    ON MangaDexUpdateFeed(MangaId);
                """),
        new(
            Version: 9,
            Name: "v009_CustomShelfIcons",
            Sql: string.Empty,
            CustomApplyAsync: ApplyCustomShelfIconsMigrationAsync),
        new(
            Version: 10,
            Name: "v010_DownloaderProAndAutoQueue",
            Sql: string.Empty,
            CustomApplyAsync: ApplyDownloaderProAndAutoQueueMigrationAsync),
        new(
            Version: 11,
            Name: "v011_ReaderPageTransition",
            Sql: string.Empty,
            CustomApplyAsync: ApplyReaderPageTransitionMigrationAsync)
    ];

    public SqliteDatabaseInitializer(SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        _connectionFactory = connectionFactory;
    }

    /// <summary>
    /// Ensures the database is initialized with WAL mode (when file-backed) and all pending migrations applied.
    /// </summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await InitializeConnectionAsync(connection, _connectionFactory.IsInMemory, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Applies pending migrations on an already-open connection (used directly for <c>:memory:</c> databases).
    /// </summary>
    public static async Task InitializeConnectionAsync(
        SqliteConnection connection,
        bool isInMemory = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        await connection.ExecuteNonQueryAsync(
            isInMemory
                ? "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;"
                : "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000; PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;",
            cancellationToken: cancellationToken).ConfigureAwait(false);

        await connection.ExecuteNonQueryAsync(
            """
            CREATE TABLE IF NOT EXISTS SchemaMigrations (
                Version INTEGER PRIMARY KEY,
                Name TEXT NOT NULL,
                AppliedAtUtc TEXT NOT NULL
            );
            """,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var appliedVersions = await ReadAppliedVersionsAsync(connection, cancellationToken).ConfigureAwait(false);

        foreach (var migration in Migrations.OrderBy(static m => m.Version))
        {
            if (appliedVersions.Contains(migration.Version))
            {
                continue;
            }

            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            if (migration.CustomApplyAsync is not null)
            {
                await migration.CustomApplyAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            }
            else if (!string.IsNullOrWhiteSpace(migration.Sql))
            {
                await connection.ExecuteNonQueryAsync(migration.Sql, transaction, cancellationToken).ConfigureAwait(false);
            }

            await using (var insertCmd = connection.CreateCommand(
                """
                INSERT INTO SchemaMigrations (Version, Name, AppliedAtUtc)
                VALUES (@Version, @Name, @AppliedAtUtc);
                """,
                transaction))
            {
                insertCmd.AddParam("@Version", migration.Version);
                insertCmd.AddParam("@Name", migration.Name);
                insertCmd.AddParam("@AppliedAtUtc", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                await insertCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<HashSet<int>> ReadAppliedVersionsAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var versions = new HashSet<int>();
        await using var command = connection.CreateCommand("SELECT Version FROM SchemaMigrations;");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            versions.Add(reader.GetInt32(0));
        }

        return versions;
    }

    private static async Task<HashSet<string>> ReadTableColumnNamesAsync(
        SqliteConnection connection,
        string pragmaSql,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var command = connection.CreateCommand(pragmaSql, transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        int nameOrdinal = reader.GetOrdinal("name");
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            columns.Add(reader.GetString(nameOrdinal));
        }

        return columns;
    }

    private static async Task ApplySeriesMetadataFieldsMigrationAsync(
        SqliteConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var existingColumns = await ReadTableColumnNamesAsync(
            connection,
            "PRAGMA table_info(Series);",
            transaction,
            cancellationToken).ConfigureAwait(false);

        if (!existingColumns.Contains("Year"))
        {
            await connection.ExecuteNonQueryAsync(
                "ALTER TABLE Series ADD COLUMN Year INTEGER NULL;",
                transaction,
                cancellationToken).ConfigureAwait(false);
        }

        if (!existingColumns.Contains("Characters"))
        {
            await connection.ExecuteNonQueryAsync(
                "ALTER TABLE Series ADD COLUMN Characters TEXT NULL;",
                transaction,
                cancellationToken).ConfigureAwait(false);
        }

        if (!existingColumns.Contains("IsMetadataUserEdited"))
        {
            await connection.ExecuteNonQueryAsync(
                "ALTER TABLE Series ADD COLUMN IsMetadataUserEdited INTEGER NOT NULL DEFAULT 0;",
                transaction,
                cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task ApplyMetadataOverhaulMigrationAsync(
        SqliteConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var existingColumns = await ReadTableColumnNamesAsync(
            connection,
            "PRAGMA table_info(Series);",
            transaction,
            cancellationToken).ConfigureAwait(false);

        if (!existingColumns.Contains("Author"))
        {
            await connection.ExecuteNonQueryAsync(
                "ALTER TABLE Series ADD COLUMN Author TEXT NULL;",
                transaction,
                cancellationToken).ConfigureAwait(false);
        }

        if (!existingColumns.Contains("SeriesName"))
        {
            await connection.ExecuteNonQueryAsync(
                "ALTER TABLE Series ADD COLUMN SeriesName TEXT NULL;",
                transaction,
                cancellationToken).ConfigureAwait(false);
        }

        bool hasWriter = existingColumns.Contains("Writer");
        bool hasPenciller = existingColumns.Contains("Penciller");
        if (hasWriter && hasPenciller)
        {
            await connection.ExecuteNonQueryAsync(
                """
                UPDATE Series
                SET Author = COALESCE(
                    NULLIF(TRIM(Writer), ''),
                    NULLIF(TRIM(Penciller), '')
                )
                WHERE TRIM(COALESCE(Author, '')) = ''
                  AND (TRIM(COALESCE(Writer, '')) <> '' OR TRIM(COALESCE(Penciller, '')) <> '');
                """,
                transaction,
                cancellationToken).ConfigureAwait(false);
        }
        else if (hasWriter)
        {
            await connection.ExecuteNonQueryAsync(
                """
                UPDATE Series
                SET Author = NULLIF(TRIM(Writer), '')
                WHERE TRIM(COALESCE(Author, '')) = ''
                  AND TRIM(COALESCE(Writer, '')) <> '';
                """,
                transaction,
                cancellationToken).ConfigureAwait(false);
        }
        else if (hasPenciller)
        {
            await connection.ExecuteNonQueryAsync(
                """
                UPDATE Series
                SET Author = NULLIF(TRIM(Penciller), '')
                WHERE TRIM(COALESCE(Author, '')) = ''
                  AND TRIM(COALESCE(Penciller, '')) <> '';
                """,
                transaction,
                cancellationToken).ConfigureAwait(false);
        }

        await connection.ExecuteNonQueryAsync(
            "CREATE INDEX IF NOT EXISTS IX_Series_SeriesName ON Series(SeriesName);",
            transaction,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task ApplyCustomShelfIconsMigrationAsync(
        SqliteConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var existingColumns = await ReadTableColumnNamesAsync(
            connection,
            "PRAGMA table_info(Shelves);",
            transaction,
            cancellationToken).ConfigureAwait(false);

        if (!existingColumns.Contains("IconKey"))
        {
            await connection.ExecuteNonQueryAsync(
                "ALTER TABLE Shelves ADD COLUMN IconKey TEXT NOT NULL DEFAULT 'BookOpen';",
                transaction,
                cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task ApplyDownloaderProAndAutoQueueMigrationAsync(
        SqliteConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var downloadColumns = await ReadTableColumnNamesAsync(
            connection,
            "PRAGMA table_info(DownloadJobs);",
            transaction,
            cancellationToken).ConfigureAwait(false);

        if (!downloadColumns.Contains("QueuePriority"))
        {
            await connection.ExecuteNonQueryAsync(
                "ALTER TABLE DownloadJobs ADD COLUMN QueuePriority INTEGER NOT NULL DEFAULT 0;",
                transaction,
                cancellationToken).ConfigureAwait(false);
        }

        await connection.ExecuteNonQueryAsync(
            "CREATE INDEX IF NOT EXISTS IX_DownloadJobs_StatusPriority ON DownloadJobs(Status, QueuePriority DESC, CreatedAtUtc ASC);",
            transaction,
            cancellationToken).ConfigureAwait(false);

        var mangaDexColumns = await ReadTableColumnNamesAsync(
            connection,
            "PRAGMA table_info(MangaDexSavedManga);",
            transaction,
            cancellationToken).ConfigureAwait(false);

        if (!mangaDexColumns.Contains("AutoDownloadUpdates"))
        {
            await connection.ExecuteNonQueryAsync(
                "ALTER TABLE MangaDexSavedManga ADD COLUMN AutoDownloadUpdates INTEGER NOT NULL DEFAULT 0;",
                transaction,
                cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task ApplyReaderPageTransitionMigrationAsync(
        SqliteConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var readerColumns = await ReadTableColumnNamesAsync(
            connection,
            "PRAGMA table_info(ReaderItemSettings);",
            transaction,
            cancellationToken).ConfigureAwait(false);

        if (!readerColumns.Contains("PageTransition"))
        {
            await connection.ExecuteNonQueryAsync(
                "ALTER TABLE ReaderItemSettings ADD COLUMN PageTransition INTEGER NOT NULL DEFAULT 0;",
                transaction,
                cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed record SchemaMigration(
        int Version,
        string Name,
        string Sql,
        Func<SqliteConnection, DbTransaction, CancellationToken, Task>? CustomApplyAsync = null);
}
