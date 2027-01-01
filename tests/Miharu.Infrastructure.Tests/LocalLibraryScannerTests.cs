using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;
using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Infrastructure.Persistence;
using Miharu.Infrastructure.Scanning;

namespace Miharu.Infrastructure.Tests;

public sealed class LocalLibraryScannerTests : IAsyncLifetime
{
    private readonly string _tempDir;
    private readonly string _libraryDir;
    private readonly string _dbPath;
    private SqliteLibraryRepository _repository = null!;
    private LocalLibraryScanner _scanner = null!;

    public LocalLibraryScannerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"miharu-scan-tests-{Guid.NewGuid():N}");
        _libraryDir = Path.Combine(_tempDir, "Library");
        _dbPath = Path.Combine(_tempDir, "miharu.db");
        Directory.CreateDirectory(_libraryDir);
    }

    public async ValueTask InitializeAsync()
    {
        var factory = new SqliteConnectionFactory(DefaultDatabasePathProvider.ForPath(_dbPath), pooling: false);
        var initializer = new SqliteDatabaseInitializer(factory);
        await initializer.InitializeAsync(TestContext.Current.CancellationToken);

        _repository = new SqliteLibraryRepository(factory);
        _scanner = new LocalLibraryScanner(_repository);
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
    public async ValueTask ScanAsync_MixedThreeTierAndTwoTierLibrary_IndexesMetadataAndNormalizesExternalIds()
    {
        var ct = TestContext.Current.CancellationToken;

        // 3-tier series: Volume folder containing both CBZ archive and image folder.
        var s1Vol1 = Path.Combine(_libraryDir, "Alpha", "Vol 1");
        Directory.CreateDirectory(s1Vol1);
        CreateCbz(
            Path.Combine(s1Vol1, "Ch 1.cbz"),
            pageNames: ["01.jpg", "02.jpg", "03.jpg"],
            comicInfoXml: """
                <ComicInfo>
                  <Series>Alpha Chronicle</Series>
                  <Title>First Step</Title>
                  <Volume>1</Volume>
                  <Number>1</Number>
                  <Summary>Opening arc.</Summary>
                  <Writer>Jane Doe</Writer>
                  <Genre>Fantasy</Genre>
                </ComicInfo>
                """);

        var s1Vol1Ch2 = Path.Combine(s1Vol1, "Ch 2");
        CreateImageFolder(s1Vol1Ch2, ["page_1.png", "page_2.webp"]);

        // 2-tier series: archive and image folder directly under series directory.
        var s2 = Path.Combine(_libraryDir, "Beta");
        Directory.CreateDirectory(s2);
        CreateCbz(Path.Combine(s2, "Ch 10.cbz"), ["01.jpg", "02.jpg"]);
        CreateImageFolder(Path.Combine(s2, "Ch 2"), ["01.jpg"]);

        // Series containing a malicious traversal archive that must be rejected without crashing the scan.
        var badArchivePath = Path.Combine(s2, "Bad.cbz");
        using (var zip = ZipFile.Open(badArchivePath, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("../evil.jpg");
            using var stream = entry.Open();
            stream.Write([1, 2, 3]);
        }

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Main", _libraryDir, SourceType.Local, DateTimeOffset.UtcNow), ct);

        var result = await _scanner.ScanAsync(root, ct);

        Assert.Equal(2, result.SeriesAdded);
        Assert.Equal(4, result.ChaptersAdded);
        Assert.Equal(0, result.SeriesRemoved);
        Assert.Equal(0, result.ChaptersRemoved);
        Assert.Single(result.Warnings);
        Assert.Contains("Bad.cbz", result.Warnings[0], StringComparison.OrdinalIgnoreCase);

        var seriesList = await _repository.GetSeriesByRootAsync(root.Id, ct);
        Assert.Equal(2, seriesList.Count);

        var alpha = Assert.Single(seriesList, static s => s.ExternalId == "Alpha");
        Assert.Equal("Alpha Chronicle", alpha.Title);
        Assert.Equal("Alpha Chronicle", alpha.SeriesName);
        Assert.Equal("Jane Doe", alpha.Author);
        Assert.Equal("Fantasy", alpha.Tags);

        var alphaChapters = await _repository.GetChaptersBySeriesAsync(alpha.Id, ct);
        Assert.Equal(2, alphaChapters.Count);
        Assert.All(alphaChapters, static c => Assert.DoesNotContain('\\', c.ExternalId));
        Assert.Equal("Vol 1/Ch 1.cbz", alphaChapters[0].ExternalId);
        Assert.Equal("First Step", alphaChapters[0].Title);
        Assert.Equal("Vol 1", alphaChapters[0].VolumeName);
        Assert.Equal(1, alphaChapters[0].VolumeNumber);
        Assert.Equal(1, alphaChapters[0].ChapterNumber);
        Assert.Equal(3, alphaChapters[0].PageCount);

        Assert.Equal("Vol 1/Ch 2", alphaChapters[1].ExternalId);
        Assert.Equal(ChapterStorageType.Directory, alphaChapters[1].StorageType);
        Assert.Equal("Vol 1", alphaChapters[1].VolumeName);
        Assert.Equal(1, alphaChapters[1].VolumeNumber);
        Assert.Equal(2, alphaChapters[1].ChapterNumber);
        Assert.Equal(2, alphaChapters[1].PageCount);

        var beta = Assert.Single(seriesList, static s => s.ExternalId == "Beta");
        var betaChapters = await _repository.GetChaptersBySeriesAsync(beta.Id, ct);
        Assert.Equal(["Ch 2", "Ch 10.cbz"], betaChapters.Select(static c => c.ExternalId).ToArray());
    }

    [Fact]
    public async ValueTask ScanAsync_IncrementalRescan_PreservesProgressAndFavoriteAndRemovesDeletedItems()
    {
        var ct = TestContext.Current.CancellationToken;

        var seriesDir = Path.Combine(_libraryDir, "Gamma");
        Directory.CreateDirectory(seriesDir);
        var ch1Path = Path.Combine(seriesDir, "Ch 1.cbz");
        var ch2Path = Path.Combine(seriesDir, "Ch 2.cbz");
        CreateCbz(ch1Path, ["01.jpg", "02.jpg"]);
        CreateCbz(ch2Path, ["01.jpg", "02.jpg"]);

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Main", _libraryDir, SourceType.Local, DateTimeOffset.UtcNow), ct);

        await _scanner.ScanAsync(root, ct);

        var series = Assert.Single(await _repository.GetSeriesByRootAsync(root.Id, ct));
        var ch1 = Assert.Single(await _repository.GetChaptersBySeriesAsync(series.Id, ct), static c => c.ExternalId == "Ch 1.cbz");

        await _repository.SetSeriesFavoriteAsync(series.Id, true, DateTimeOffset.UtcNow, ct);
        await _repository.UpsertReadingProgressAsync(new ReadingProgress(
            ch1.Id, series.Id, CurrentPageIndex: 1, TotalPages: 2, IsCompleted: false,
            ReadingMode.SinglePage, ReadingDirection.RightToLeft, DateTimeOffset.UtcNow), ct);

        // Delete Ch 2 and add Ch 3 while leaving Ch 1 untouched.
        File.Delete(ch2Path);
        CreateCbz(Path.Combine(seriesDir, "Ch 3.cbz"), ["01.jpg", "02.jpg", "03.jpg"]);

        var rescan = await _scanner.ScanAsync(root, ct);

        Assert.Equal(0, rescan.SeriesAdded);
        Assert.Equal(0, rescan.SeriesRemoved);
        Assert.Equal(1, rescan.ChaptersAdded);
        Assert.Equal(1, rescan.ChaptersRemoved);
        Assert.Equal(1, rescan.ChaptersUnchanged);

        var persistedSeries = await _repository.GetSeriesByIdAsync(series.Id, ct);
        Assert.NotNull(persistedSeries);
        Assert.True(persistedSeries.IsFavorite);

        var persistedProgress = await _repository.GetReadingProgressAsync(ch1.Id, ct);
        Assert.NotNull(persistedProgress);
        Assert.Equal(1, persistedProgress.CurrentPageIndex);

        var remaining = await _repository.GetChaptersBySeriesAsync(series.Id, ct);
        Assert.Equal(["Ch 1.cbz", "Ch 3.cbz"], remaining.Select(static c => c.ExternalId).ToArray());
    }

    [Fact]
    public async ValueTask ScanAsync_LooseImagesInSeriesFolder_CreatesSingleChapterWithDotExternalId()
    {
        var ct = TestContext.Current.CancellationToken;
        var oneshotDir = Path.Combine(_libraryDir, "Oneshot");
        CreateImageFolder(oneshotDir, ["01.jpg", "02.jpg", "03.png"]);

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Main", _libraryDir, SourceType.Local, DateTimeOffset.UtcNow), ct);

        var result = await _scanner.ScanAsync(root, ct);

        Assert.Equal(1, result.SeriesAdded);
        Assert.Equal(1, result.ChaptersAdded);

        var series = Assert.Single(await _repository.GetSeriesByRootAsync(root.Id, ct));
        var chapter = Assert.Single(await _repository.GetChaptersBySeriesAsync(series.Id, ct));
        Assert.Equal(".", chapter.ExternalId);
        Assert.Equal("Oneshot", chapter.Title);
        Assert.Equal(3, chapter.PageCount);
    }

    [Fact]
    public async ValueTask ScanAsync_RemovedSeriesDirectory_DeletesSeriesAndCascadesChapters()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempSeriesDir = Path.Combine(_libraryDir, "Ephemeral");
        Directory.CreateDirectory(tempSeriesDir);
        CreateCbz(Path.Combine(tempSeriesDir, "Ch 1.cbz"), ["01.jpg"]);

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Main", _libraryDir, SourceType.Local, DateTimeOffset.UtcNow), ct);

        await _scanner.ScanAsync(root, ct);
        var series = Assert.Single(await _repository.GetSeriesByRootAsync(root.Id, ct));
        Assert.Single(await _repository.GetChaptersBySeriesAsync(series.Id, ct));

        Directory.Delete(tempSeriesDir, recursive: true);

        var rescan = await _scanner.ScanAsync(root, ct);
        Assert.Equal(1, rescan.SeriesRemoved);
        Assert.Empty(await _repository.GetSeriesByRootAsync(root.Id, ct));
        Assert.Empty(await _repository.GetChaptersBySeriesAsync(series.Id, ct));
    }

    [Fact]
    public void NormalizeRelativeExternalId_ConvertsBackslashesToForwardSlashes()
    {
        var baseDir = Path.Combine(_libraryDir, "SeriesA");
        var nested = Path.Combine(baseDir, "Vol 1", "Ch 01.cbz");

        var externalId = LocalLibraryScanner.NormalizeRelativeExternalId(baseDir, nested);

        Assert.Equal("Vol 1/Ch 01.cbz", externalId);
        Assert.DoesNotContain('\\', externalId);
    }

    [Fact]
    public async ValueTask ScanAsync_NestedCategorySubFolders_IndexesMultiSegmentSeriesExternalIds()
    {
        var ct = TestContext.Current.CancellationToken;

        // Category subfolder with 2-tier series: Library/Action/One Piece/Ch 1.cbz
        var actionOnePiece = Path.Combine(_libraryDir, "Action", "One Piece");
        Directory.CreateDirectory(actionOnePiece);
        CreateCbz(Path.Combine(actionOnePiece, "Ch 1.cbz"), ["01.jpg", "02.jpg"]);

        // Category subfolder with 3-tier volume series: Library/Action/Naruto/Vol 1/Ch 1.cbz
        var actionNarutoVol1 = Path.Combine(_libraryDir, "Action", "Naruto", "Vol 1");
        Directory.CreateDirectory(actionNarutoVol1);
        CreateCbz(Path.Combine(actionNarutoVol1, "Ch 1.cbz"), ["01.jpg"]);

        // Direct series at root: Library/Standalone/Ch 1.cbz
        var standalone = Path.Combine(_libraryDir, "Standalone");
        Directory.CreateDirectory(standalone);
        CreateCbz(Path.Combine(standalone, "Ch 1.cbz"), ["01.jpg"]);

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Main", _libraryDir, SourceType.Local, DateTimeOffset.UtcNow), ct);

        var result = await _scanner.ScanAsync(root, ct);

        Assert.Equal(3, result.SeriesAdded);
        Assert.Equal(3, result.ChaptersAdded);

        var seriesList = await _repository.GetSeriesByRootAsync(root.Id, ct);
        Assert.Equal(3, seriesList.Count);
        Assert.Contains(seriesList, static s => s.ExternalId == "Action/One Piece");
        Assert.Contains(seriesList, static s => s.ExternalId == "Action/Naruto");
        Assert.Contains(seriesList, static s => s.ExternalId == "Standalone");

        var naruto = Assert.Single(seriesList, static s => s.ExternalId == "Action/Naruto");
        var narutoChapters = await _repository.GetChaptersBySeriesAsync(naruto.Id, ct);
        var narutoCh1 = Assert.Single(narutoChapters);
        Assert.Equal("Vol 1/Ch 1.cbz", narutoCh1.ExternalId);
        Assert.Equal("Vol 1", narutoCh1.VolumeName);
    }

    [Fact]
    public async ValueTask ScanAsync_ReadsComicInfoFromFolderAndArchiveAndPreservesUserEdits()
    {
        var ct = TestContext.Current.CancellationToken;

        // Series 1: ComicInfo.xml inside the series folder
        var folderSeriesDir = Path.Combine(_libraryDir, "FolderMeta");
        Directory.CreateDirectory(folderSeriesDir);
        File.WriteAllText(
            Path.Combine(folderSeriesDir, "ComicInfo.xml"),
            """
            <ComicInfo>
              <Series>Frieren: Beyond Journey's End</Series>
              <Writer>Kanehito Yamada</Writer>
              <Penciller>Tsukasa Abe</Penciller>
              <Year>2020</Year>
              <Tags>Fantasy, Adventure</Tags>
              <Characters>Frieren, Fern, Stark</Characters>
              <Summary>After the defeat of the Demon King.</Summary>
            </ComicInfo>
            """);
        CreateCbz(Path.Combine(folderSeriesDir, "Ch 1.cbz"), ["01.jpg"]);

        // Series 2: ComicInfo.xml inside the first .cbz archive only
        var archiveSeriesDir = Path.Combine(_libraryDir, "ArchiveMeta");
        Directory.CreateDirectory(archiveSeriesDir);
        CreateCbz(
            Path.Combine(archiveSeriesDir, "Ch 1.cbz"),
            ["01.jpg"],
            """
            <ComicInfo>
              <Series>Dungeon Meshi</Series>
              <Writer>Ryoko Kui</Writer>
              <Year>2014</Year>
              <Tags>Comedy, Fantasy</Tags>
              <Characters>Laios, Marcille, Chilchuck, Senshi</Characters>
              <Summary>Cooking monsters in the dungeon.</Summary>
            </ComicInfo>
            """);

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Main", _libraryDir, SourceType.Local, DateTimeOffset.UtcNow), ct);

        var scan1 = await _scanner.ScanAsync(root, ct);
        Assert.Equal(2, scan1.SeriesAdded);

        var folderSeries = await _repository.GetSeriesByExternalIdAsync(root.Id, "FolderMeta", ct);
        Assert.NotNull(folderSeries);
        Assert.Equal("Frieren: Beyond Journey's End", folderSeries.Title);
        Assert.Equal("Frieren: Beyond Journey's End", folderSeries.SeriesName);
        Assert.Equal("Kanehito Yamada", folderSeries.Author);
        Assert.Equal(2020, folderSeries.Year);
        Assert.Equal("Frieren, Fern, Stark", folderSeries.Characters);
        Assert.False(folderSeries.IsMetadataUserEdited);

        var archiveSeries = await _repository.GetSeriesByExternalIdAsync(root.Id, "ArchiveMeta", ct);
        Assert.NotNull(archiveSeries);
        Assert.Equal("Dungeon Meshi", archiveSeries.Title);
        Assert.Equal("Dungeon Meshi", archiveSeries.SeriesName);
        Assert.Equal("Ryoko Kui", archiveSeries.Author);
        Assert.Equal(2014, archiveSeries.Year);
        Assert.Equal("Laios, Marcille, Chilchuck, Senshi", archiveSeries.Characters);

        // User edits FolderMeta metadata -> subsequent rescan must NOT overwrite user edits
        var edited = await _repository.UpdateSeriesMetadataAsync(
            folderSeries.Id,
            new SeriesMetadataUpdate(
                Title: "Frieren (Custom Title)",
                SeriesName: "Frieren Series",
                Author: "Custom Author",
                Year: 2021,
                Tags: "Favorite, Fantasy",
                Characters: "Frieren, Himmel",
                IsMetadataUserEdited: true),
            DateTimeOffset.UtcNow,
            ct);
        Assert.NotNull(edited);
        Assert.True(edited.IsMetadataUserEdited);

        var scan2 = await _scanner.ScanAsync(root, ct);
        Assert.Equal(0, scan2.SeriesUpdated);

        var reloaded = await _repository.GetSeriesByIdAsync(folderSeries.Id, ct);
        Assert.NotNull(reloaded);
        Assert.Equal("Frieren (Custom Title)", reloaded.Title);
        Assert.Equal("Frieren Series", reloaded.SeriesName);
        Assert.Equal("Custom Author", reloaded.Author);
        Assert.Equal(2021, reloaded.Year);
        Assert.Equal("Favorite, Fantasy", reloaded.Tags);
        Assert.Equal("Frieren, Himmel", reloaded.Characters);
        Assert.True(reloaded.IsMetadataUserEdited);

        // ReadSeriesComicInfo helper reads both folder and first-archive metadata directly
        var folderComicInfo = _scanner.ReadSeriesComicInfo(folderSeriesDir);
        Assert.NotNull(folderComicInfo);
        Assert.Equal("Frieren: Beyond Journey's End", folderComicInfo.Series);
        Assert.Equal(2020, folderComicInfo.Year);

        var archiveComicInfo = _scanner.ReadSeriesComicInfo(archiveSeriesDir);
        Assert.NotNull(archiveComicInfo);
        Assert.Equal("Dungeon Meshi", archiveComicInfo.Series);
        Assert.Equal(2014, archiveComicInfo.Year);
    }

    [Fact]
    public async ValueTask ScanAsync_MultiChunkBatchedScan_EliminatesNPlusOneAndPreservesProgressAndEdits()
    {
        var ct = TestContext.Current.CancellationToken;
        var rootDir = Path.Combine(_tempDir, "batched-root");
        Directory.CreateDirectory(rootDir);

        const int seriesCount = 11;
        const int chaptersPerSeries = 20; // 11 * (1 + 20) = 231 ops (> MaxOperationsPerBatch = 200)
        for (int s = 0; s < seriesCount; s++)
        {
            var seriesDir = Path.Combine(rootDir, $"Series {s:D2}");
            for (int c = 0; c < chaptersPerSeries; c++)
            {
                CreateImageFolder(Path.Combine(seriesDir, $"Ch {c + 1:D2}"), ["001.jpg"]);
            }
        }

        var spy = new SpyLibraryRepository(_repository);
        var scanner = new LocalLibraryScanner(spy);
        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Batched", rootDir, SourceType.Local, DateTimeOffset.UtcNow, null),
            ct);

        var scan1 = await scanner.ScanAsync(root, ct);
        Assert.Equal(seriesCount, scan1.SeriesAdded);
        Assert.Equal(seriesCount * chaptersPerSeries, scan1.ChaptersAdded);
        Assert.Equal(0, spy.GetChaptersBySeriesCalls);
        Assert.Equal(1, spy.GetChaptersByRootCalls);
        Assert.True(spy.ApplyScanBatchCalls >= 2, $"Expected multiple batches, got {spy.ApplyScanBatchCalls}.");

        var bulkChapters = await _repository.GetChaptersByRootAsync(root.Id, ct);
        Assert.Equal(seriesCount, bulkChapters.Count);

        // Prepare mutations for incremental re-scan: progress, user-edited metadata, deleted chapter, modified chapter, deleted series.
        var allSeries = (await _repository.GetSeriesByRootAsync(root.Id, ct))
            .OrderBy(static s => s.ExternalId, StringComparer.Ordinal)
            .ToList();
        var s0Chapters = bulkChapters[allSeries[0].Id];
        await _repository.UpsertReadingProgressAsync(
            new ReadingProgress(s0Chapters[0].Id, allSeries[0].Id, 0, 1, IsCompleted: true, ReadingMode.SinglePage, ReadingDirection.RightToLeft, DateTimeOffset.UtcNow),
            ct);
        await _repository.UpdateSeriesMetadataAsync(
            allSeries[0].Id,
            new SeriesMetadataUpdate("Custom Series 00", null, "Manual Author", null, null, null, IsMetadataUserEdited: true),
            DateTimeOffset.UtcNow,
            ct);

        // Delete 1 chapter from Series 01.
        Directory.Delete(Path.Combine(rootDir, "Series 01", "Ch 01"), recursive: true);
        // Modify 1 chapter from Series 02 (add second page).
        File.WriteAllBytes(Path.Combine(rootDir, "Series 02", "Ch 01", "002.jpg"), Encoding.UTF8.GetBytes("page2"));
        // Remove Series 10 completely.
        Directory.Delete(Path.Combine(rootDir, "Series 10"), recursive: true);

        spy.ResetCounters();
        var scan2 = await scanner.ScanAsync(root, ct);

        Assert.Equal(0, spy.GetChaptersBySeriesCalls);
        Assert.Equal(1, spy.GetChaptersByRootCalls);
        Assert.Equal(1, scan2.SeriesRemoved);
        Assert.Equal(1, scan2.ChaptersRemoved);
        Assert.Equal(1, scan2.ChaptersUpdated);
        Assert.Equal((seriesCount - 1) * chaptersPerSeries - 2, scan2.ChaptersUnchanged);

        var reloadedS0 = await _repository.GetSeriesByIdAsync(allSeries[0].Id, ct);
        Assert.NotNull(reloadedS0);
        Assert.Equal("Custom Series 00", reloadedS0.Title);
        Assert.True(reloadedS0.IsMetadataUserEdited);

        var preservedProgress = await _repository.GetReadingProgressAsync(s0Chapters[0].Id, ct);
        Assert.NotNull(preservedProgress);
        Assert.True(preservedProgress.IsCompleted);
    }

    [Fact]
    public async ValueTask ApplyScanBatchAsync_FailureMidTransaction_RollsBackAtomically()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Rollback", Path.Combine(_tempDir, "rollback"), SourceType.Local, DateTimeOffset.UtcNow, null),
            ct);

        var now = DateTimeOffset.UtcNow;
        var existingSeries = await _repository.UpsertSeriesAsync(
            new Series(Guid.NewGuid(), root.Id, SourceType.Local, "Existing", "Existing", "Existing", null, null, null, null, false, null, null, now, now),
            ct);
        var existingChapter = await _repository.UpsertChapterAsync(
            new Chapter(Guid.NewGuid(), existingSeries.Id, SourceType.Local, "Ch1.cbz", "Ch 1", null, null, 1, "Ch1", ChapterStorageType.Archive, "Ch1.cbz", 10, 100, now, null, null, null, null, now, now),
            ct);

        var validNewSeries = new Series(Guid.NewGuid(), root.Id, SourceType.Local, "NewSeries", "NewSeries", "NewSeries", null, null, null, null, false, null, null, now, now);
        var validNewChapter = new Chapter(Guid.NewGuid(), validNewSeries.Id, SourceType.Local, "Ch1.cbz", "Ch 1", null, null, 1, "Ch1", ChapterStorageType.Archive, "Ch1.cbz", 5, 50, now, null, null, null, null, now, now);
        var invalidFkChapter = new Chapter(Guid.NewGuid(), Guid.NewGuid(), SourceType.Local, "Bad.cbz", "Bad", null, null, 1, "Bad", ChapterStorageType.Archive, "Bad.cbz", 1, 1, now, null, null, null, null, now, now);

        var badBatch = new LibraryScanBatch(
            SeriesToUpsert: [validNewSeries],
            ChaptersToUpsert: [validNewChapter, invalidFkChapter],
            ChapterIdsToDelete: [existingChapter.Id],
            SeriesIdsToDelete: []);

        await Assert.ThrowsAnyAsync<Exception>(() => _repository.ApplyScanBatchAsync(badBatch, ct));

        // Entire transaction must have rolled back: new series absent, existing chapter intact.
        Assert.Null(await _repository.GetSeriesByIdAsync(validNewSeries.Id, ct));
        Assert.NotNull(await _repository.GetChapterByIdAsync(existingChapter.Id, ct));
    }

    [Fact]
    public async ValueTask ScanAsync_CancelledDuringBatch_DoesNotAdvanceLastScannedAtUtc()
    {
        var ct = TestContext.Current.CancellationToken;
        var rootDir = Path.Combine(_tempDir, "cancel-root");
        CreateImageFolder(Path.Combine(rootDir, "Series A", "Ch 01"), ["001.jpg"]);

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Cancel", rootDir, SourceType.Local, DateTimeOffset.UtcNow, null),
            ct);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var spy = new SpyLibraryRepository(_repository)
        {
            CancelBeforeApplyBatch = cts
        };
        var scanner = new LocalLibraryScanner(spy);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scanner.ScanAsync(root, cts.Token));

        var reloadedRoot = await _repository.GetLibraryRootByIdAsync(root.Id, ct);
        Assert.NotNull(reloadedRoot);
        Assert.Null(reloadedRoot.LastScannedAtUtc);
        Assert.Empty(await _repository.GetSeriesByRootAsync(root.Id, ct));
    }

    private sealed class SpyLibraryRepository(ILibraryRepository inner) : ILibraryRepository
    {
        public int GetChaptersBySeriesCalls { get; private set; }
        public int GetChaptersByRootCalls { get; private set; }
        public int ApplyScanBatchCalls { get; private set; }
        public CancellationTokenSource? CancelBeforeApplyBatch { get; init; }

        public void ResetCounters()
        {
            GetChaptersBySeriesCalls = 0;
            GetChaptersByRootCalls = 0;
            ApplyScanBatchCalls = 0;
        }

        public Task<LibraryRoot> UpsertLibraryRootAsync(LibraryRoot root, CancellationToken cancellationToken = default) => inner.UpsertLibraryRootAsync(root, cancellationToken);
        public Task<LibraryRoot?> GetLibraryRootByIdAsync(Guid id, CancellationToken cancellationToken = default) => inner.GetLibraryRootByIdAsync(id, cancellationToken);
        public Task<IReadOnlyList<LibraryRoot>> GetLibraryRootsAsync(CancellationToken cancellationToken = default) => inner.GetLibraryRootsAsync(cancellationToken);
        public Task DeleteLibraryRootAsync(Guid id, CancellationToken cancellationToken = default) => inner.DeleteLibraryRootAsync(id, cancellationToken);
        public Task UpdateLibraryRootLastScannedAsync(Guid id, DateTimeOffset scannedAtUtc, CancellationToken cancellationToken = default) => inner.UpdateLibraryRootLastScannedAsync(id, scannedAtUtc, cancellationToken);
        public Task<Series> UpsertSeriesAsync(Series series, CancellationToken cancellationToken = default) => inner.UpsertSeriesAsync(series, cancellationToken);
        public Task<Series?> GetSeriesByIdAsync(Guid id, CancellationToken cancellationToken = default) => inner.GetSeriesByIdAsync(id, cancellationToken);
        public Task<Series?> GetSeriesByExternalIdAsync(Guid libraryRootId, string externalId, CancellationToken cancellationToken = default) => inner.GetSeriesByExternalIdAsync(libraryRootId, externalId, cancellationToken);
        public Task<IReadOnlyList<Series>> GetAllSeriesAsync(CancellationToken cancellationToken = default) => inner.GetAllSeriesAsync(cancellationToken);
        public Task<IReadOnlyList<Series>> GetSeriesByRootAsync(Guid libraryRootId, CancellationToken cancellationToken = default) => inner.GetSeriesByRootAsync(libraryRootId, cancellationToken);
        public Task<IReadOnlyList<Series>> GetFavoriteSeriesAsync(CancellationToken cancellationToken = default) => inner.GetFavoriteSeriesAsync(cancellationToken);
        public Task SetSeriesFavoriteAsync(Guid seriesId, bool isFavorite, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default) => inner.SetSeriesFavoriteAsync(seriesId, isFavorite, updatedAtUtc, cancellationToken);
        public Task UpdateSeriesCoverAsync(Guid seriesId, string? coverPath, string? dominantColorHex, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default) => inner.UpdateSeriesCoverAsync(seriesId, coverPath, dominantColorHex, updatedAtUtc, cancellationToken);
        public Task<Series?> UpdateSeriesMetadataAsync(Guid seriesId, SeriesMetadataUpdate metadata, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default) => inner.UpdateSeriesMetadataAsync(seriesId, metadata, updatedAtUtc, cancellationToken);
        public Task DeleteSeriesAsync(Guid id, CancellationToken cancellationToken = default) => inner.DeleteSeriesAsync(id, cancellationToken);
        public Task<Chapter> UpsertChapterAsync(Chapter chapter, CancellationToken cancellationToken = default) => inner.UpsertChapterAsync(chapter, cancellationToken);
        public Task<Chapter?> GetChapterByIdAsync(Guid id, CancellationToken cancellationToken = default) => inner.GetChapterByIdAsync(id, cancellationToken);
        public Task<Chapter?> GetChapterByExternalIdAsync(Guid seriesId, string externalId, CancellationToken cancellationToken = default) => inner.GetChapterByExternalIdAsync(seriesId, externalId, cancellationToken);

        public Task<IReadOnlyList<Chapter>> GetChaptersBySeriesAsync(Guid seriesId, CancellationToken cancellationToken = default)
        {
            GetChaptersBySeriesCalls++;
            return inner.GetChaptersBySeriesAsync(seriesId, cancellationToken);
        }

        public Task<IReadOnlyDictionary<Guid, IReadOnlyList<Chapter>>> GetChaptersByRootAsync(Guid libraryRootId, CancellationToken cancellationToken = default)
        {
            GetChaptersByRootCalls++;
            return inner.GetChaptersByRootAsync(libraryRootId, cancellationToken);
        }

        public Task ApplyScanBatchAsync(LibraryScanBatch batch, CancellationToken cancellationToken = default)
        {
            ApplyScanBatchCalls++;
            if (CancelBeforeApplyBatch is not null)
            {
                CancelBeforeApplyBatch.Cancel();
            }

            return inner.ApplyScanBatchAsync(batch, cancellationToken);
        }

        public Task DeleteChapterAsync(Guid id, CancellationToken cancellationToken = default) => inner.DeleteChapterAsync(id, cancellationToken);
        public Task UpsertReadingProgressAsync(ReadingProgress progress, CancellationToken cancellationToken = default) => inner.UpsertReadingProgressAsync(progress, cancellationToken);
        public Task<ReadingProgress?> GetReadingProgressAsync(Guid chapterId, CancellationToken cancellationToken = default) => inner.GetReadingProgressAsync(chapterId, cancellationToken);
        public Task<IReadOnlyList<ReadingProgress>> GetReadingProgressBySeriesAsync(Guid seriesId, CancellationToken cancellationToken = default) => inner.GetReadingProgressBySeriesAsync(seriesId, cancellationToken);
        public Task DeleteReadingProgressAsync(Guid chapterId, CancellationToken cancellationToken = default) => inner.DeleteReadingProgressAsync(chapterId, cancellationToken);
        public Task<IReadOnlyList<ContinueReadingItem>> GetContinueReadingAsync(int limit = 20, CancellationToken cancellationToken = default) => inner.GetContinueReadingAsync(limit, cancellationToken);
        public Task<IReadOnlyList<SeriesProgressSummary>> GetSeriesProgressSummariesAsync(CancellationToken cancellationToken = default) => inner.GetSeriesProgressSummariesAsync(cancellationToken);
        public Task<IReadOnlyList<Shelf>> GetShelvesAsync(CancellationToken cancellationToken = default) => inner.GetShelvesAsync(cancellationToken);
        public Task<Shelf> CreateShelfAsync(string name, string? iconKey = null, CancellationToken cancellationToken = default) => inner.CreateShelfAsync(name, iconKey, cancellationToken);
        public Task<Shelf?> RenameShelfAsync(Guid shelfId, string newName, string? iconKey = null, CancellationToken cancellationToken = default) => inner.RenameShelfAsync(shelfId, newName, iconKey, cancellationToken);
        public Task ReorderShelvesAsync(IReadOnlyList<Guid> orderedShelfIds, CancellationToken cancellationToken = default) => inner.ReorderShelvesAsync(orderedShelfIds, cancellationToken);
        public Task DeleteShelfAsync(Guid shelfId, CancellationToken cancellationToken = default) => inner.DeleteShelfAsync(shelfId, cancellationToken);
        public Task AddSeriesToShelfAsync(Guid shelfId, Guid seriesId, CancellationToken cancellationToken = default) => inner.AddSeriesToShelfAsync(shelfId, seriesId, cancellationToken);
        public Task RemoveSeriesFromShelfAsync(Guid shelfId, Guid seriesId, CancellationToken cancellationToken = default) => inner.RemoveSeriesFromShelfAsync(shelfId, seriesId, cancellationToken);
        public Task<IReadOnlyList<Guid>> GetSeriesIdsInShelfAsync(Guid shelfId, CancellationToken cancellationToken = default) => inner.GetSeriesIdsInShelfAsync(shelfId, cancellationToken);
        public Task<IReadOnlyList<Guid>> GetShelfIdsForSeriesAsync(Guid seriesId, CancellationToken cancellationToken = default) => inner.GetShelfIdsForSeriesAsync(seriesId, cancellationToken);
        public Task<IReadOnlyDictionary<Guid, IReadOnlySet<Guid>>> GetAllShelfSeriesMapAsync(CancellationToken cancellationToken = default) => inner.GetAllShelfSeriesMapAsync(cancellationToken);
        public Task SetSeriesFavoriteBatchAsync(IReadOnlyList<Guid> seriesIds, bool isFavorite, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default) => inner.SetSeriesFavoriteBatchAsync(seriesIds, isFavorite, updatedAtUtc, cancellationToken);
        public Task SetSeriesShelfMembershipBatchAsync(Guid shelfId, IReadOnlyList<Guid> seriesIds, bool isMember, CancellationToken cancellationToken = default) => inner.SetSeriesShelfMembershipBatchAsync(shelfId, seriesIds, isMember, cancellationToken);
        public Task SetSeriesCompletedBatchAsync(IReadOnlyList<Guid> seriesIds, bool isCompleted, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default) => inner.SetSeriesCompletedBatchAsync(seriesIds, isCompleted, updatedAtUtc, cancellationToken);
        public Task<IReadOnlyList<Series>> UpdateSeriesMetadataBatchAsync(IReadOnlyList<Guid> seriesIds, BatchSeriesMetadataUpdate update, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default) => inner.UpdateSeriesMetadataBatchAsync(seriesIds, update, updatedAtUtc, cancellationToken);
    }

    private static void CreateCbz(string path, IEnumerable<string> pageNames, string? comicInfoXml = null)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var page in pageNames)
        {
            var entry = zip.CreateEntry(page);
            using var stream = entry.Open();
            stream.Write(Encoding.UTF8.GetBytes($"img:{page}"));
        }

        if (comicInfoXml is not null)
        {
            var entry = zip.CreateEntry("ComicInfo.xml");
            using var stream = entry.Open();
            stream.Write(Encoding.UTF8.GetBytes(comicInfoXml));
        }
    }

    private static void CreateImageFolder(string directory, IEnumerable<string> pageNames)
    {
        Directory.CreateDirectory(directory);
        foreach (var page in pageNames)
        {
            File.WriteAllBytes(Path.Combine(directory, page), Encoding.UTF8.GetBytes($"img:{page}"));
        }
    }
}
