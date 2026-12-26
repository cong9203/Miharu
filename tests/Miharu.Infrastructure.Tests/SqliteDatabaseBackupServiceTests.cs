using Miharu.Core.Models;
using Miharu.Infrastructure.Persistence;

namespace Miharu.Infrastructure.Tests;

public sealed class SqliteDatabaseBackupServiceTests : IDisposable
{
    private readonly string _tempDir;

    public SqliteDatabaseBackupServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"miharu-backup-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup errors.
        }
    }

    [Fact]
    public async Task ExportAndRestoreBackup_RoundTripsLibraryDataSafely()
    {
        string dbPath = Path.Combine(_tempDir, "live.db");
        string backupPath = Path.Combine(_tempDir, "export.db");

        var pathProvider = DefaultDatabasePathProvider.ForPath(dbPath);
        var factory = new SqliteConnectionFactory(pathProvider);
        var initializer = new SqliteDatabaseInitializer(factory);
        var repository = new SqliteLibraryRepository(factory);
        var backupService = new SqliteDatabaseBackupService(factory, initializer);

        await initializer.InitializeAsync(TestContext.Current.CancellationToken);

        var root = new LibraryRoot(Guid.NewGuid(), "Manga", @"C:\Manga", SourceType.Local, DateTimeOffset.UtcNow);
        await repository.UpsertLibraryRootAsync(root, TestContext.Current.CancellationToken);

        var series = new Series(
            Id: Guid.NewGuid(),
            LibraryRootId: root.Id,
            SourceType: SourceType.Local,
            ExternalId: "Action/TestSeries",
            Title: "Test Series",
            SortTitle: "Test Series",
            Summary: "Synopsis",
            Writer: "Author A",
            Penciller: null,
            Tags: "Action",
            CoverPath: null,
            DominantColorHex: "#6366F1",
            IsFavorite: true,
            PreferredReadingMode: ReadingMode.SinglePage,
            PreferredReadingDirection: ReadingDirection.RightToLeft,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            UpdatedAtUtc: DateTimeOffset.UtcNow,
            Year: 2024,
            Characters: "Hero",
            IsMetadataUserEdited: true);
        await repository.UpsertSeriesAsync(series, TestContext.Current.CancellationToken);

        // Export backup
        await backupService.ExportBackupAsync(backupPath, TestContext.Current.CancellationToken);
        Assert.True(File.Exists(backupPath));

        // Mutate live database (delete root -> cascades series)
        await repository.DeleteLibraryRootAsync(root.Id, TestContext.Current.CancellationToken);
        IReadOnlyList<Series> emptySeries = await repository.GetAllSeriesAsync(TestContext.Current.CancellationToken);
        Assert.Empty(emptySeries);

        // Restore backup
        await backupService.RestoreBackupAsync(backupPath, TestContext.Current.CancellationToken);

        IReadOnlyList<LibraryRoot> restoredRoots = await repository.GetLibraryRootsAsync(TestContext.Current.CancellationToken);
        IReadOnlyList<Series> restoredSeries = await repository.GetAllSeriesAsync(TestContext.Current.CancellationToken);

        Assert.Single(restoredRoots);
        Assert.Single(restoredSeries);
        Assert.Equal("Test Series", restoredSeries[0].Title);
        Assert.True(restoredSeries[0].IsFavorite);
        Assert.Equal(2024, restoredSeries[0].Year);
    }

    [Fact]
    public async Task RestoreBackup_RejectsNonSqliteFileWithoutCorruptingLiveDatabase()
    {
        string dbPath = Path.Combine(_tempDir, "live2.db");
        string corruptPath = Path.Combine(_tempDir, "not-a-db.db");
        await File.WriteAllTextAsync(corruptPath, "this is not a sqlite database", TestContext.Current.CancellationToken);

        var pathProvider = DefaultDatabasePathProvider.ForPath(dbPath);
        var factory = new SqliteConnectionFactory(pathProvider);
        var initializer = new SqliteDatabaseInitializer(factory);
        var repository = new SqliteLibraryRepository(factory);
        var backupService = new SqliteDatabaseBackupService(factory, initializer);

        await initializer.InitializeAsync(TestContext.Current.CancellationToken);
        var root = new LibraryRoot(Guid.NewGuid(), "KeepMe", @"C:\KeepMe", SourceType.Local, DateTimeOffset.UtcNow);
        await repository.UpsertLibraryRootAsync(root, TestContext.Current.CancellationToken);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            backupService.RestoreBackupAsync(corruptPath, TestContext.Current.CancellationToken));

        IReadOnlyList<LibraryRoot> roots = await repository.GetLibraryRootsAsync(TestContext.Current.CancellationToken);
        Assert.Single(roots);
        Assert.Equal("KeepMe", roots[0].Name);
    }
}
