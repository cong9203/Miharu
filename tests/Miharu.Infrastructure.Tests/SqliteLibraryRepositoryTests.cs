using Microsoft.Data.Sqlite;
using Miharu.Core.Models;
using Miharu.Infrastructure.Persistence;

namespace Miharu.Infrastructure.Tests;

public sealed class SqliteLibraryRepositoryTests : IAsyncLifetime
{
    private readonly string _tempDir;
    private readonly string _dbPath;
    private SqliteConnectionFactory _connectionFactory = null!;
    private SqliteDatabaseInitializer _initializer = null!;
    private SqliteLibraryRepository _repository = null!;

    public SqliteLibraryRepositoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"miharu-db-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "miharu.db");
    }

    public async ValueTask InitializeAsync()
    {
        var pathProvider = DefaultDatabasePathProvider.ForPath(_dbPath, StorageMode.Portable);
        _connectionFactory = new SqliteConnectionFactory(pathProvider, pooling: false);
        _initializer = new SqliteDatabaseInitializer(_connectionFactory);
        await _initializer.InitializeAsync(TestContext.Current.CancellationToken);
        _repository = new SqliteLibraryRepository(_connectionFactory);
    }

    public ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }

        return ValueTask.CompletedTask;
    }

    [Fact]
    public async ValueTask Initialize_FileBackedDatabase_EnablesWalAndForeignKeysAndIsIdempotent()
    {
        // Re-running initialization must succeed without duplicating migrations.
        await _initializer.InitializeAsync(TestContext.Current.CancellationToken);

        await using var connection = await _connectionFactory.OpenConnectionAsync(TestContext.Current.CancellationToken);
        var ct = TestContext.Current.CancellationToken;
        var journalMode = await QueryScalarAsync<string>(connection, "PRAGMA journal_mode;", ct);
        var foreignKeys = await QueryScalarAsync<long>(connection, "PRAGMA foreign_keys;", ct);
        var migrationCount = await QueryScalarAsync<long>(connection, "SELECT COUNT(*) FROM SchemaMigrations;", ct);

        Assert.Equal("wal", journalMode, ignoreCase: true);
        Assert.Equal(1, foreignKeys);
        Assert.Equal(10, migrationCount);
    }

    [Fact]
    public async ValueTask InitializeConnection_InMemoryDatabase_AppliesMigrationsAndEnablesForeignKeys()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);

        await SqliteDatabaseInitializer.InitializeConnectionAsync(connection, isInMemory: true, ct);

        var foreignKeys = await QueryScalarAsync<long>(connection, "PRAGMA foreign_keys;", ct);
        var tableCount = await QueryScalarAsync<long>(
            connection,
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('LibraryRoots', 'Series', 'Chapters', 'ReadingProgress', 'SchemaMigrations');",
            ct);

        Assert.Equal(1, foreignKeys);
        Assert.Equal(5, tableCount);
    }

    private static async Task<T> QueryScalarAsync<T>(SqliteConnection connection, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        object? result = await command.ExecuteScalarAsync(ct);
        return (T)Convert.ChangeType(result!, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void DefaultDatabasePathProvider_SupportsPortableAndInstalledModes()
    {
        var appBase = Path.Combine(_tempDir, "app");
        var localAppData = Path.Combine(_tempDir, "localappdata");
        Directory.CreateDirectory(appBase);

        var installed = DefaultDatabasePathProvider.Create(appBaseDirectory: appBase, localAppDataDirectory: localAppData);
        Assert.Equal(StorageMode.Installed, installed.Mode);
        Assert.Equal(Path.Combine(localAppData, "Miharu", "miharu.db"), installed.DatabasePath);

        File.WriteAllText(Path.Combine(appBase, DefaultDatabasePathProvider.PortableMarkerFileName), string.Empty);
        var portable = DefaultDatabasePathProvider.Create(appBaseDirectory: appBase, localAppDataDirectory: localAppData);
        Assert.Equal(StorageMode.Portable, portable.Mode);
        Assert.Equal(Path.Combine(appBase, "data", "miharu.db"), portable.DatabasePath);
    }

    [Fact]
    public async ValueTask UpsertSeries_OnConflict_PreservesIdFavoriteCoverAndDominantColor()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Manga", @"D:\Manga", SourceType.Local, now),
            ct);

        var original = await _repository.UpsertSeriesAsync(new Series(
            Guid.NewGuid(), root.Id, SourceType.Local, "Berserk", "Berserk", "Berserk",
            "Miura", "Seinen", "covers/berserk.webp", "#3A1F2D",
            IsFavorite: false, PreferredReadingMode: ReadingMode.SinglePage,
            PreferredReadingDirection: ReadingDirection.RightToLeft, now, now), ct);

        await _repository.SetSeriesFavoriteAsync(original.Id, true, now.AddMinutes(1), ct);

        // Simulate scanner upsert where CoverPath, DominantColorHex, and IsFavorite are unset/default.
        var updated = await _repository.UpsertSeriesAsync(new Series(
            Guid.NewGuid(), root.Id, SourceType.Local, "Berserk", "Berserk Deluxe", "Berserk Deluxe",
            "Kentaro Miura", "Dark Fantasy",
            CoverPath: null, DominantColorHex: null, IsFavorite: false,
            PreferredReadingMode: null, PreferredReadingDirection: null,
            now.AddMinutes(2), now.AddMinutes(2),
            SeriesName: "Berserk Saga"), ct);

        Assert.Equal(original.Id, updated.Id);
        Assert.Equal("Berserk Deluxe", updated.Title);
        Assert.Equal("Kentaro Miura", updated.Author);
        Assert.Equal("Berserk Saga", updated.SeriesName);
        Assert.True(updated.IsFavorite);
        Assert.Equal("covers/berserk.webp", updated.CoverPath);
        Assert.Equal("#3A1F2D", updated.DominantColorHex);
        Assert.Equal(ReadingMode.SinglePage, updated.PreferredReadingMode);
        Assert.Equal(ReadingDirection.RightToLeft, updated.PreferredReadingDirection);

        var favorites = await _repository.GetFavoriteSeriesAsync(ct);
        Assert.Single(favorites);
        Assert.Equal(original.Id, favorites[0].Id);
    }

    [Fact]
    public async ValueTask GetContinueReading_ReturnsMostRecentChapterPerSeriesOrderedDescending()
    {
        var ct = TestContext.Current.CancellationToken;
        var baseTime = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Manga", @"D:\Manga", SourceType.Local, baseTime), ct);

        var seriesA = await _repository.UpsertSeriesAsync(new Series(
            Guid.NewGuid(), root.Id, SourceType.Local, "SeriesA", "Series A", "Series A",
            null, null, null, null, false, null, null, baseTime, baseTime), ct);

        var seriesB = await _repository.UpsertSeriesAsync(new Series(
            Guid.NewGuid(), root.Id, SourceType.Local, "SeriesB", "Series B", "Series B",
            null, null, null, null, false, null, null, baseTime, baseTime), ct);

        var chA1 = await _repository.UpsertChapterAsync(new Chapter(
            Guid.NewGuid(), seriesA.Id, SourceType.Local, "Ch 1.cbz", "Ch 1",
            null, null, 1, "Ch 1", ChapterStorageType.Archive, @"D:\Manga\SeriesA\Ch 1.cbz",
            20, 1000, baseTime, null, null, null, null, baseTime, baseTime), ct);

        var chA2 = await _repository.UpsertChapterAsync(new Chapter(
            Guid.NewGuid(), seriesA.Id, SourceType.Local, "Ch 2.cbz", "Ch 2",
            null, null, 2, "Ch 2", ChapterStorageType.Archive, @"D:\Manga\SeriesA\Ch 2.cbz",
            22, 1100, baseTime, null, null, null, null, baseTime, baseTime), ct);

        var chB1 = await _repository.UpsertChapterAsync(new Chapter(
            Guid.NewGuid(), seriesB.Id, SourceType.Local, "Ch 1.cbz", "Ch 1",
            null, null, 1, "Ch 1", ChapterStorageType.Archive, @"D:\Manga\SeriesB\Ch 1.cbz",
            18, 900, baseTime, null, null, null, null, baseTime, baseTime), ct);

        await _repository.UpsertReadingProgressAsync(new ReadingProgress(
            chA1.Id, seriesA.Id, 19, 20, true, ReadingMode.SinglePage, ReadingDirection.RightToLeft, baseTime.AddHours(1)), ct);
        await _repository.UpsertReadingProgressAsync(new ReadingProgress(
            chB1.Id, seriesB.Id, 5, 18, false, ReadingMode.Webtoon, ReadingDirection.TopToBottom, baseTime.AddHours(2)), ct);
        await _repository.UpsertReadingProgressAsync(new ReadingProgress(
            chA2.Id, seriesA.Id, 7, 22, false, ReadingMode.SinglePage, ReadingDirection.RightToLeft, baseTime.AddHours(3)), ct);

        var continueReading = await _repository.GetContinueReadingAsync(limit: 10, ct);

        Assert.Equal(2, continueReading.Count);
        Assert.Equal(seriesA.Id, continueReading[0].Series.Id);
        Assert.Equal(chA2.Id, continueReading[0].Chapter.Id);
        Assert.Equal(7, continueReading[0].Progress.CurrentPageIndex);

        Assert.Equal(seriesB.Id, continueReading[1].Series.Id);
        Assert.Equal(chB1.Id, continueReading[1].Chapter.Id);
    }

    [Fact]
    public async ValueTask DeleteLibraryRoot_CascadesSeriesChaptersAndProgress()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Temp", @"D:\Temp", SourceType.Local, now), ct);
        var series = await _repository.UpsertSeriesAsync(new Series(
            Guid.NewGuid(), root.Id, SourceType.Local, "S1", "S1", "S1",
            null, null, null, null, false, null, null, now, now), ct);
        var chapter = await _repository.UpsertChapterAsync(new Chapter(
            Guid.NewGuid(), series.Id, SourceType.Local, "C1.cbz", "C1",
            null, null, 1, "C1", ChapterStorageType.Archive, @"D:\Temp\S1\C1.cbz",
            10, 100, now, null, null, null, null, now, now), ct);
        await _repository.UpsertReadingProgressAsync(new ReadingProgress(
            chapter.Id, series.Id, 3, 10, false, ReadingMode.SinglePage, ReadingDirection.RightToLeft, now), ct);

        await _repository.DeleteLibraryRootAsync(root.Id, ct);

        Assert.Null(await _repository.GetSeriesByIdAsync(series.Id, ct));
        Assert.Null(await _repository.GetChapterByIdAsync(chapter.Id, ct));
        Assert.Null(await _repository.GetReadingProgressAsync(chapter.Id, ct));
    }

    [Fact]
    public async ValueTask GetSeriesProgressSummaries_AggregatesChapterCountsAndLastRead()
    {
        var ct = TestContext.Current.CancellationToken;
        var baseTime = new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero);

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Manga", @"D:\Manga", SourceType.Local, baseTime), ct);

        var seriesA = await _repository.UpsertSeriesAsync(new Series(
            Guid.NewGuid(), root.Id, SourceType.Local, "SeriesA", "Series A", "Series A",
            null, null, null, null, false, null, null, baseTime, baseTime), ct);
        var seriesB = await _repository.UpsertSeriesAsync(new Series(
            Guid.NewGuid(), root.Id, SourceType.Local, "SeriesB", "Series B", "Series B",
            null, null, null, null, false, null, null, baseTime, baseTime), ct);

        var chA1 = await _repository.UpsertChapterAsync(new Chapter(
            Guid.NewGuid(), seriesA.Id, SourceType.Local, "Ch 1.cbz", "Ch 1",
            null, null, 1, "Ch 1", ChapterStorageType.Archive, @"D:\Manga\SeriesA\Ch 1.cbz",
            20, 1000, baseTime, null, null, null, null, baseTime, baseTime), ct);
        var chA2 = await _repository.UpsertChapterAsync(new Chapter(
            Guid.NewGuid(), seriesA.Id, SourceType.Local, "Ch 2.cbz", "Ch 2",
            null, null, 2, "Ch 2", ChapterStorageType.Archive, @"D:\Manga\SeriesA\Ch 2.cbz",
            24, 1200, baseTime, null, null, null, null, baseTime, baseTime), ct);

        await _repository.UpsertReadingProgressAsync(new ReadingProgress(
            chA1.Id, seriesA.Id, 19, 20, true, ReadingMode.SinglePage, ReadingDirection.RightToLeft, baseTime.AddHours(1)), ct);
        await _repository.UpsertReadingProgressAsync(new ReadingProgress(
            chA2.Id, seriesA.Id, 4, 24, false, ReadingMode.SinglePage, ReadingDirection.RightToLeft, baseTime.AddHours(3)), ct);

        var summaries = (await _repository.GetSeriesProgressSummariesAsync(ct))
            .ToDictionary(static s => s.SeriesId);

        Assert.Equal(2, summaries.Count);

        var summaryA = summaries[seriesA.Id];
        Assert.Equal(2, summaryA.TotalChapters);
        Assert.Equal(1, summaryA.CompletedChapters);
        Assert.Equal(baseTime.AddHours(3), summaryA.LastReadAtUtc);

        var summaryB = summaries[seriesB.Id];
        Assert.Equal(0, summaryB.TotalChapters);
        Assert.Equal(0, summaryB.CompletedChapters);
        Assert.Null(summaryB.LastReadAtUtc);
    }

    [Fact]
    public async ValueTask UpdateSeriesMetadata_PersistsFieldsAndPreservesUserEditedFlagAcrossUpserts()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Manga", @"D:\Manga", SourceType.Local, now), ct);

        var inserted = await _repository.UpsertSeriesAsync(new Series(
            Guid.NewGuid(), root.Id, SourceType.Local, "Berserk", "Berserk", "Berserk",
            "Kentaro Miura", "Action",
            null, null, false, null, null, now, now,
            Year: 1989, Characters: "Guts", IsMetadataUserEdited: false, SeriesName: "Berserk"), ct);

        Assert.Equal(1989, inserted.Year);
        Assert.Equal("Guts", inserted.Characters);
        Assert.Equal("Berserk", inserted.SeriesName);
        Assert.False(inserted.IsMetadataUserEdited);

        var updated = await _repository.UpdateSeriesMetadataAsync(
            inserted.Id,
            new SeriesMetadataUpdate(
                Title: "Berserk Deluxe",
                SeriesName: "Berserk Franchise",
                Author: "Kentaro Miura / Studio Gaga",
                Year: 1990,
                Tags: "Dark Fantasy, Seinen",
                Characters: "Guts, Casca, Griffith",
                IsMetadataUserEdited: true),
            now.AddMinutes(5),
            ct);

        Assert.NotNull(updated);
        Assert.Equal("Berserk Deluxe", updated.Title);
        Assert.Equal("Berserk Deluxe", updated.SortTitle);
        Assert.Equal("Berserk Franchise", updated.SeriesName);
        Assert.Equal("Kentaro Miura / Studio Gaga", updated.Author);
        Assert.Equal(1990, updated.Year);
        Assert.Equal("Dark Fantasy, Seinen", updated.Tags);
        Assert.Equal("Guts, Casca, Griffith", updated.Characters);
        Assert.True(updated.IsMetadataUserEdited);

        // Subsequent scanner UpsertSeriesAsync must NOT overwrite user-edited fields
        var afterRescanUpsert = await _repository.UpsertSeriesAsync(inserted with
        {
            Title = "Scanner Title",
            SortTitle = "Scanner Title",
            Author = "Scanner Author",
            SeriesName = "Scanner Series",
            Year = 1988,
            Characters = "Scanner Char",
            UpdatedAtUtc = now.AddMinutes(10)
        }, ct);

        Assert.Equal("Berserk Deluxe", afterRescanUpsert.Title);
        Assert.Equal("Berserk Franchise", afterRescanUpsert.SeriesName);
        Assert.Equal("Kentaro Miura / Studio Gaga", afterRescanUpsert.Author);
        Assert.Equal(1990, afterRescanUpsert.Year);
        Assert.Equal("Guts, Casca, Griffith", afterRescanUpsert.Characters);
        Assert.True(afterRescanUpsert.IsMetadataUserEdited);

        // Re-running migrations on an already-migrated DB is idempotent
        await _initializer.InitializeAsync(ct);
        var fetched = await _repository.GetSeriesByIdAsync(inserted.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal("Berserk Deluxe", fetched.Title);
    }

    [Fact]
    public async ValueTask InitializeConnectionAsync_V003Migration_BackfillsAuthorFromWriterOrPencillerIdempotently()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);

        // Simulate a v002 database before v003_MetadataOverhaul runs
        await using (var setupCmd = connection.CreateCommand())
        {
            setupCmd.CommandText = """
                CREATE TABLE SchemaMigrations (Version INTEGER PRIMARY KEY, Name TEXT NOT NULL, AppliedAtUtc TEXT NOT NULL);
                INSERT INTO SchemaMigrations VALUES (1, 'v001_InitialSchema', '2026-01-01T00:00:00Z');
                INSERT INTO SchemaMigrations VALUES (2, 'v002_SeriesMetadataFields', '2026-01-01T00:00:00Z');

                CREATE TABLE LibraryRoots (Id TEXT PRIMARY KEY, Name TEXT NOT NULL, Path TEXT NOT NULL UNIQUE, SourceType INTEGER NOT NULL, CreatedAtUtc TEXT NOT NULL, LastScannedAtUtc TEXT NULL);
                CREATE TABLE Series (
                    Id TEXT PRIMARY KEY, LibraryRootId TEXT NOT NULL, SourceType INTEGER NOT NULL, ExternalId TEXT NOT NULL,
                    Title TEXT NOT NULL, SortTitle TEXT NOT NULL, Summary TEXT NULL, Writer TEXT NULL, Penciller TEXT NULL,
                    Tags TEXT NULL, Year INTEGER NULL, Characters TEXT NULL, IsMetadataUserEdited INTEGER NOT NULL DEFAULT 0,
                    CoverPath TEXT NULL, DominantColorHex TEXT NULL, IsFavorite INTEGER NOT NULL DEFAULT 0,
                    PreferredReadingMode INTEGER NULL, PreferredReadingDirection INTEGER NULL,
                    CreatedAtUtc TEXT NOT NULL, UpdatedAtUtc TEXT NOT NULL
                );

                INSERT INTO LibraryRoots VALUES ('11111111-1111-1111-1111-111111111111', 'Root', 'D:\Manga', 0, '2026-01-01T00:00:00Z', NULL);
                INSERT INTO Series (Id, LibraryRootId, SourceType, ExternalId, Title, SortTitle, Writer, Penciller, CreatedAtUtc, UpdatedAtUtc)
                VALUES
                    ('22222222-2222-2222-2222-222222222222', '11111111-1111-1111-1111-111111111111', 0, 'S1', 'WithWriter', 'WithWriter', 'Writer Name', 'Artist Name', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z'),
                    ('33333333-3333-3333-3333-333333333333', '11111111-1111-1111-1111-111111111111', 0, 'S2', 'OnlyPenciller', 'OnlyPenciller', '', 'Fallback Artist', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z');
                """;
            await setupCmd.ExecuteNonQueryAsync(ct);
        }

        await SqliteDatabaseInitializer.InitializeConnectionAsync(connection, isInMemory: true, ct);
        await SqliteDatabaseInitializer.InitializeConnectionAsync(connection, isInMemory: true, ct);

        string? author1;
        await using (var query1 = connection.CreateCommand())
        {
            query1.CommandText = "SELECT Author FROM Series WHERE ExternalId = 'S1';";
            author1 = await query1.ExecuteScalarAsync(ct) as string;
        }

        string? author2;
        await using (var query2 = connection.CreateCommand())
        {
            query2.CommandText = "SELECT Author FROM Series WHERE ExternalId = 'S2';";
            author2 = await query2.ExecuteScalarAsync(ct) as string;
        }

        Assert.Equal("Writer Name", author1);
        Assert.Equal("Fallback Artist", author2);
    }

    [Fact]
    public async ValueTask Initialize_V010DownloaderProAndAutoQueue_AddsColumnsAndIsIdempotent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await _initializer.InitializeAsync(ct);
        await _initializer.InitializeAsync(ct);

        await using var connection = await _connectionFactory.OpenConnectionAsync(ct);
        long downloadColExists = await QueryScalarAsync<long>(
            connection,
            "SELECT COUNT(*) FROM pragma_table_info('DownloadJobs') WHERE name = 'QueuePriority';",
            ct);
        long mangaDexColExists = await QueryScalarAsync<long>(
            connection,
            "SELECT COUNT(*) FROM pragma_table_info('MangaDexSavedManga') WHERE name = 'AutoDownloadUpdates';",
            ct);
        long indexExists = await QueryScalarAsync<long>(
            connection,
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'IX_DownloadJobs_StatusPriority';",
            ct);

        Assert.Equal(1, downloadColExists);
        Assert.Equal(1, mangaDexColExists);
        Assert.Equal(1, indexExists);
    }

    [Fact]
    public async ValueTask Shelves_CrudReorderingAndSeriesMembership_WorkEndToEnd()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Manga", @"D:\Manga", SourceType.Local, now), ct);
        var seriesA = await _repository.UpsertSeriesAsync(new Series(
            Guid.NewGuid(), root.Id, SourceType.Local, "SeriesA", "Series A", "Series A",
            null, null, null, null, false, null, null, now, now), ct);
        var seriesB = await _repository.UpsertSeriesAsync(new Series(
            Guid.NewGuid(), root.Id, SourceType.Local, "SeriesB", "Series B", "Series B",
            null, null, null, null, false, null, null, now, now), ct);

        Shelf shelf1 = await _repository.CreateShelfAsync("  Reading List  ", cancellationToken: ct);
        Shelf shelf2 = await _repository.CreateShelfAsync("Classics", cancellationToken: ct);
        Shelf shelf3 = await _repository.CreateShelfAsync("Completed", cancellationToken: ct);

        Assert.Equal("Reading List", shelf1.Name);
        Assert.Equal(0, shelf1.SortOrder);
        Assert.Equal(1, shelf2.SortOrder);
        Assert.Equal(2, shelf3.SortOrder);

        // Rename shelf
        Shelf? renamed = await _repository.RenameShelfAsync(shelf2.Id, "All-Time Classics", cancellationToken: ct);
        Assert.NotNull(renamed);
        Assert.Equal("All-Time Classics", renamed.Name);

        // Reorder shelves (Move shelf3 to top, shelf1 to middle, shelf2 to bottom)
        await _repository.ReorderShelvesAsync([shelf3.Id, shelf1.Id, shelf2.Id], ct);
        IReadOnlyList<Shelf> ordered = await _repository.GetShelvesAsync(ct);
        Assert.Equal([shelf3.Id, shelf1.Id, shelf2.Id], ordered.Select(static s => s.Id).ToArray());
        Assert.Equal([0, 1, 2], ordered.Select(static s => s.SortOrder).ToArray());

        // Add / query / remove series membership (idempotent add)
        await _repository.AddSeriesToShelfAsync(shelf1.Id, seriesA.Id, ct);
        await _repository.AddSeriesToShelfAsync(shelf1.Id, seriesA.Id, ct);
        await _repository.AddSeriesToShelfAsync(shelf1.Id, seriesB.Id, ct);
        await _repository.AddSeriesToShelfAsync(shelf3.Id, seriesA.Id, ct);

        IReadOnlyList<Guid> inShelf1 = await _repository.GetSeriesIdsInShelfAsync(shelf1.Id, ct);
        Assert.Equal(2, inShelf1.Count);
        Assert.Contains(seriesA.Id, inShelf1);
        Assert.Contains(seriesB.Id, inShelf1);

        IReadOnlyList<Guid> shelvesForA = await _repository.GetShelfIdsForSeriesAsync(seriesA.Id, ct);
        Assert.Equal([shelf3.Id, shelf1.Id], shelvesForA); // Respects shelf SortOrder

        IReadOnlyDictionary<Guid, IReadOnlySet<Guid>> map = await _repository.GetAllShelfSeriesMapAsync(ct);
        Assert.Equal(2, map[shelf1.Id].Count);
        Assert.Single(map[shelf3.Id]);

        await _repository.RemoveSeriesFromShelfAsync(shelf1.Id, seriesB.Id, ct);
        IReadOnlyList<Guid> afterRemove = await _repository.GetSeriesIdsInShelfAsync(shelf1.Id, ct);
        Assert.Equal([seriesA.Id], afterRemove);
    }

    [Fact]
    public async ValueTask CreateShelf_EnforcesMaxFourCustomShelvesAndNonEmptyName()
    {
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await _repository.CreateShelfAsync("   ", cancellationToken: ct));

        await _repository.CreateShelfAsync("Shelf 1", cancellationToken: ct);
        await _repository.CreateShelfAsync("Shelf 2", cancellationToken: ct);
        await _repository.CreateShelfAsync("Shelf 3", cancellationToken: ct);
        await _repository.CreateShelfAsync("Shelf 4", cancellationToken: ct);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _repository.CreateShelfAsync("Shelf 5", cancellationToken: ct));

        IReadOnlyList<Shelf> shelves = await _repository.GetShelvesAsync(ct);
        Assert.Equal(Shelf.MaxCustomShelves, shelves.Count);
    }

    [Fact]
    public async ValueTask DeleteShelf_IsNonDestructiveToSeriesAndDiskFiles()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;

        string seriesDir = Path.Combine(_tempDir, "MyManga");
        Directory.CreateDirectory(seriesDir);
        string chapterFile = Path.Combine(seriesDir, "ch01.cbz");
        await File.WriteAllTextAsync(chapterFile, "dummy-cbz", ct);

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Manga", _tempDir, SourceType.Local, now), ct);
        var series = await _repository.UpsertSeriesAsync(new Series(
            Guid.NewGuid(), root.Id, SourceType.Local, "MyManga", "My Manga", "My Manga",
            null, null, null, null, false, null, null, now, now), ct);

        Shelf shelf = await _repository.CreateShelfAsync("Favorites Extra", cancellationToken: ct);
        await _repository.AddSeriesToShelfAsync(shelf.Id, series.Id, ct);

        await _repository.DeleteShelfAsync(shelf.Id, ct);

        Assert.Empty(await _repository.GetShelvesAsync(ct));
        Assert.Empty(await _repository.GetSeriesIdsInShelfAsync(shelf.Id, ct));
        Assert.Empty(await _repository.GetShelfIdsForSeriesAsync(series.Id, ct));

        // Series row and disk file MUST remain completely untouched.
        Series? remainingSeries = await _repository.GetSeriesByIdAsync(series.Id, ct);
        Assert.NotNull(remainingSeries);
        Assert.Equal("My Manga", remainingSeries.Title);
        Assert.True(File.Exists(chapterFile));
    }

    [Fact]
    public async ValueTask DeleteSeries_CascadesShelfMembershipLinksWhilePreservingShelf()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Manga", @"D:\Manga", SourceType.Local, now), ct);
        var series = await _repository.UpsertSeriesAsync(new Series(
            Guid.NewGuid(), root.Id, SourceType.Local, "TempSeries", "Temp Series", "Temp Series",
            null, null, null, null, false, null, null, now, now), ct);

        Shelf shelf = await _repository.CreateShelfAsync("Keep Me", cancellationToken: ct);
        await _repository.AddSeriesToShelfAsync(shelf.Id, series.Id, ct);

        await _repository.DeleteSeriesAsync(series.Id, ct);

        IReadOnlyList<Shelf> shelves = await _repository.GetShelvesAsync(ct);
        Assert.Single(shelves);
        Assert.Equal(shelf.Id, shelves[0].Id);
        Assert.Empty(await _repository.GetSeriesIdsInShelfAsync(shelf.Id, ct));
    }

    [Fact]
    public async ValueTask GetSeriesProgressSummariesAsync_AggregatesTotalPagesReadPagesAndStartedChapters()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Manga", @"D:\Manga", SourceType.Local, now), ct);
        var series = await _repository.UpsertSeriesAsync(new Series(
            Guid.NewGuid(), root.Id, SourceType.Local, "ProgressSeries", "Progress Series", "Progress Series",
            null, null, null, null, false, null, null, now, now), ct);

        var ch1 = await _repository.UpsertChapterAsync(new Chapter(
            Guid.NewGuid(), series.Id, SourceType.Local, "ch1", "Chapter 1", null, null, 1, "0001",
            ChapterStorageType.Archive, @"D:\Manga\ProgressSeries\ch1.cbz", 20, 1024, now,
            null, null, null, null, now, now), ct);
        var ch2 = await _repository.UpsertChapterAsync(new Chapter(
            Guid.NewGuid(), series.Id, SourceType.Local, "ch2", "Chapter 2", null, null, 2, "0002",
            ChapterStorageType.Archive, @"D:\Manga\ProgressSeries\ch2.cbz", 36, 2048, now,
            null, null, null, null, now, now), ct);

        // Ch1 completed (20/20), Ch2 in progress at page index 9 (10/36 read)
        await _repository.UpsertReadingProgressAsync(
            new ReadingProgress(ch1.Id, series.Id, 19, 20, true, ReadingMode.SinglePage, ReadingDirection.RightToLeft, now.AddMinutes(-5)), ct);
        await _repository.UpsertReadingProgressAsync(
            new ReadingProgress(ch2.Id, series.Id, 9, 36, false, ReadingMode.SinglePage, ReadingDirection.RightToLeft, now), ct);

        IReadOnlyList<SeriesProgressSummary> summaries = await _repository.GetSeriesProgressSummariesAsync(ct);
        SeriesProgressSummary summary = Assert.Single(summaries, s => s.SeriesId == series.Id);

        Assert.Equal(2, summary.TotalChapters);
        Assert.Equal(1, summary.CompletedChapters);
        Assert.Equal(56, summary.TotalPages);
        Assert.Equal(30, summary.ReadPages);
        Assert.Equal(2, summary.StartedChapters);
        Assert.Equal(ReadingStatus.Reading, LibraryFilterCriteria.ComputeReadingStatus(summary));
    }

    [Fact]
    public async ValueTask CustomShelfIcons_V009MigrationPersistsAndNormalizesIconKey()
    {
        var ct = TestContext.Current.CancellationToken;

        Shelf created = await _repository.CreateShelfAsync("Hot Picks", "Flame", ct);
        Assert.Equal("Flame", created.IconKey);

        Shelf fallback = await _repository.CreateShelfAsync("Default", "NotARealIcon", ct);
        Assert.Equal(Shelf.DefaultIconKey, fallback.IconKey);

        Shelf? updated = await _repository.RenameShelfAsync(created.Id, "Top Tier", "Crown", ct);
        Assert.NotNull(updated);
        Assert.Equal("Top Tier", updated.Name);
        Assert.Equal("Crown", updated.IconKey);

        // Renaming without iconKey preserves existing iconKey.
        Shelf? renamedOnly = await _repository.RenameShelfAsync(created.Id, "Hall of Fame", iconKey: null, ct);
        Assert.NotNull(renamedOnly);
        Assert.Equal("Crown", renamedOnly.IconKey);

        // Re-running migrations is idempotent.
        await _initializer.InitializeAsync(ct);
        IReadOnlyList<Shelf> shelves = await _repository.GetShelvesAsync(ct);
        Assert.Equal("Crown", shelves.Single(s => s.Id == created.Id).IconKey);
    }

    [Fact]
    public async ValueTask BatchTransactions_UpdateFavoritesShelvesCompletionAndMetadataAtomically()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Manga", @"D:\Manga", SourceType.Local, now), ct);
        var s1 = await _repository.UpsertSeriesAsync(new Series(
            Guid.NewGuid(), root.Id, SourceType.Local, "S1", "Series 1", "Series 1",
            "Author A", "Action", null, null, false, null, null, now, now, 2020, "Hero"), ct);
        var s2 = await _repository.UpsertSeriesAsync(new Series(
            Guid.NewGuid(), root.Id, SourceType.Local, "S2", "Series 2", "Series 2",
            "Author B", "Drama", null, null, false, null, null, now, now, 2021, null), ct);

        await _repository.UpsertChapterAsync(new Chapter(
            Guid.NewGuid(), s1.Id, SourceType.Local, "c1", "Ch 1", null, null, 1, "0001",
            ChapterStorageType.Archive, @"D:\Manga\S1\c1.cbz", 12, 100, now, null, null, null, null, now, now), ct);
        await _repository.UpsertChapterAsync(new Chapter(
            Guid.NewGuid(), s2.Id, SourceType.Local, "c1", "Ch 1", null, null, 1, "0001",
            ChapterStorageType.Archive, @"D:\Manga\S2\c1.cbz", 18, 100, now, null, null, null, null, now, now), ct);

        // Favorites batch
        await _repository.SetSeriesFavoriteBatchAsync([s1.Id, s2.Id], true, now, ct);
        Assert.Equal(2, (await _repository.GetFavoriteSeriesAsync(ct)).Count);

        // Shelf membership batch
        Shelf shelf = await _repository.CreateShelfAsync("Batch Shelf", "Lightning", ct);
        await _repository.SetSeriesShelfMembershipBatchAsync(shelf.Id, [s1.Id, s2.Id], true, ct);
        Assert.Equal(2, (await _repository.GetSeriesIdsInShelfAsync(shelf.Id, ct)).Count);
        await _repository.SetSeriesShelfMembershipBatchAsync(shelf.Id, [s1.Id], false, ct);
        Assert.Single(await _repository.GetSeriesIdsInShelfAsync(shelf.Id, ct));

        // Completion batch (read + unread)
        await _repository.SetSeriesCompletedBatchAsync([s1.Id, s2.Id], true, now, ct);
        IReadOnlyList<SeriesProgressSummary> afterRead = await _repository.GetSeriesProgressSummariesAsync(ct);
        Assert.All(afterRead, static p => Assert.Equal(1, p.CompletedChapters));

        await _repository.SetSeriesCompletedBatchAsync([s1.Id], false, now, ct);
        SeriesProgressSummary s1Summary = (await _repository.GetSeriesProgressSummariesAsync(ct)).Single(p => p.SeriesId == s1.Id);
        Assert.Equal(0, s1Summary.CompletedChapters);

        // Metadata batch (merge tags without wiping Author/Year/Characters)
        var batchUpdate = new BatchSeriesMetadataUpdate(
            ApplyTags: true,
            Tags: "Sci-Fi, action",
            TagsMode: BatchMultiValueMode.Merge);
        IReadOnlyList<Series> updated = await _repository.UpdateSeriesMetadataBatchAsync([s1.Id, s2.Id], batchUpdate, now, ct);
        Assert.Equal(2, updated.Count);

        Series? s1After = await _repository.GetSeriesByIdAsync(s1.Id, ct);
        Series? s2After = await _repository.GetSeriesByIdAsync(s2.Id, ct);
        Assert.Equal("Author A", s1After?.Author);
        Assert.Equal("Action, Sci-Fi", s1After?.Tags);
        Assert.Equal("Hero", s1After?.Characters);
        Assert.True(s1After?.IsMetadataUserEdited);
        Assert.Equal("Author B", s2After?.Author);
        Assert.Equal("Drama, Sci-Fi, action", s2After?.Tags);
    }
}
