using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;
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
        Assert.Equal("Opening arc.", alpha.Summary);
        Assert.Equal("Jane Doe", alpha.Writer);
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
        Assert.Equal("Kanehito Yamada", folderSeries.Writer);
        Assert.Equal("Tsukasa Abe", folderSeries.Penciller);
        Assert.Equal(2020, folderSeries.Year);
        Assert.Equal("Frieren, Fern, Stark", folderSeries.Characters);
        Assert.False(folderSeries.IsMetadataUserEdited);

        var archiveSeries = await _repository.GetSeriesByExternalIdAsync(root.Id, "ArchiveMeta", ct);
        Assert.NotNull(archiveSeries);
        Assert.Equal("Dungeon Meshi", archiveSeries.Title);
        Assert.Equal("Ryoko Kui", archiveSeries.Writer);
        Assert.Equal(2014, archiveSeries.Year);
        Assert.Equal("Laios, Marcille, Chilchuck, Senshi", archiveSeries.Characters);

        // User edits FolderMeta metadata -> subsequent rescan must NOT overwrite user edits
        var edited = await _repository.UpdateSeriesMetadataAsync(
            folderSeries.Id,
            new SeriesMetadataUpdate(
                Title: "Frieren (Custom Title)",
                Writer: "Custom Writer",
                Penciller: "Custom Artist",
                Year: 2021,
                Tags: "Favorite, Fantasy",
                Characters: "Frieren, Himmel",
                Summary: "User edited summary.",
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
        Assert.Equal("Custom Writer", reloaded.Writer);
        Assert.Equal("Custom Artist", reloaded.Penciller);
        Assert.Equal(2021, reloaded.Year);
        Assert.Equal("Favorite, Fantasy", reloaded.Tags);
        Assert.Equal("Frieren, Himmel", reloaded.Characters);
        Assert.Equal("User edited summary.", reloaded.Summary);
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
