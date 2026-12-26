using System.IO.Compression;
using Microsoft.Data.Sqlite;
using Miharu.Core.Models;
using Miharu.Infrastructure.Archives;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.Persistence;
using Miharu.Infrastructure.Scanning;
using SkiaSharp;

namespace Miharu.Infrastructure.Tests;

public sealed class CoverSyncServiceTests : IAsyncLifetime
{
    private readonly string _tempDir;
    private readonly string _libraryDir;
    private readonly string _cacheDir;
    private readonly string _dbPath;
    private SqliteLibraryRepository _repository = null!;
    private LocalLibraryScanner _scanner = null!;
    private CoverSyncService _coverSyncService = null!;

    public CoverSyncServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"miharu-cover-sync-tests-{Guid.NewGuid():N}");
        _libraryDir = Path.Combine(_tempDir, "Library");
        _cacheDir = Path.Combine(_tempDir, "Cache", "covers");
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
        var coverPipeline = new SkiaCoverPipeline(DefaultCachePathProvider.ForDirectory(_cacheDir), new LocalMangaSource());
        _coverSyncService = new CoverSyncService(_repository, coverPipeline, maxConcurrency: 2);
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
    public async ValueTask SyncLibraryRootAsync_PopulatesCoversPreservesFlagsSkipsSecondRunAndSurvivesCorruptCover()
    {
        var ct = TestContext.Current.CancellationToken;

        // Valid series backed by a CBZ archive with a real PNG page.
        var goodDir = Path.Combine(_libraryDir, "GoodSeries");
        Directory.CreateDirectory(goodDir);
        CreateCbzWithPng(Path.Combine(goodDir, "Ch 1.cbz"), "01.png", 600, 900, new SKColor(190, 45, 95));

        // Corrupt series with invalid image bytes inside an otherwise valid archive.
        var corruptDir = Path.Combine(_libraryDir, "CorruptSeries");
        Directory.CreateDirectory(corruptDir);
        using (var zip = ZipFile.Open(Path.Combine(corruptDir, "Ch 1.cbz"), ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("01.jpg");
            using var stream = entry.Open();
            stream.Write("not-a-real-image"u8);
        }

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Main", _libraryDir, SourceType.Local, DateTimeOffset.UtcNow), ct);
        await _scanner.ScanAsync(root, ct);

        var allSeries = await _repository.GetSeriesByRootAsync(root.Id, ct);
        var goodSeries = Assert.Single(allSeries, static s => s.ExternalId == "GoodSeries");
        var goodChapter = Assert.Single(await _repository.GetChaptersBySeriesAsync(goodSeries.Id, ct));

        await _repository.SetSeriesFavoriteAsync(goodSeries.Id, true, DateTimeOffset.UtcNow, ct);
        await _repository.UpsertReadingProgressAsync(new ReadingProgress(
            goodChapter.Id, goodSeries.Id, 0, 1, false,
            ReadingMode.SinglePage, ReadingDirection.RightToLeft, DateTimeOffset.UtcNow), ct);

        // First sync: GoodSeries succeeds, CorruptSeries records warning without crashing.
        var firstSync = await _coverSyncService.SyncLibraryRootAsync(root, cancellationToken: ct);
        Assert.Equal(1, firstSync.Updated);
        Assert.Equal(0, firstSync.Skipped);
        Assert.Equal(1, firstSync.Failed);
        Assert.Single(firstSync.Warnings);

        var updatedGood = await _repository.GetSeriesByIdAsync(goodSeries.Id, ct);
        Assert.NotNull(updatedGood);
        Assert.NotNull(updatedGood.CoverPath);
        Assert.True(File.Exists(updatedGood.CoverPath));
        Assert.Matches("^#[0-9A-F]{6}$", updatedGood.DominantColorHex!);
        Assert.True(updatedGood.IsFavorite);
        Assert.NotNull(await _repository.GetReadingProgressAsync(goodChapter.Id, ct));

        // Second sync: GoodSeries is skipped cleanly.
        var secondSync = await _coverSyncService.SyncLibraryRootAsync(root, cancellationToken: ct);
        Assert.Equal(0, secondSync.Updated);
        Assert.Equal(1, secondSync.Skipped);
        Assert.Equal(1, secondSync.Failed);
    }

    [Fact]
    public async ValueTask SyncLibraryRootAsync_WhenCoverFileExistsButDbColorMissing_BackfillsColorFromCache()
    {
        var ct = TestContext.Current.CancellationToken;
        var seriesDir = Path.Combine(_libraryDir, "BackfillSeries");
        Directory.CreateDirectory(seriesDir);
        CreateCbzWithPng(Path.Combine(seriesDir, "Ch 1.cbz"), "01.png", 400, 600, new SKColor(40, 140, 220));

        var root = await _repository.UpsertLibraryRootAsync(
            new LibraryRoot(Guid.NewGuid(), "Main", _libraryDir, SourceType.Local, DateTimeOffset.UtcNow), ct);
        await _scanner.ScanAsync(root, ct);

        var series = Assert.Single(await _repository.GetSeriesByRootAsync(root.Id, ct));
        var firstSync = await _coverSyncService.SyncLibraryRootAsync(root, cancellationToken: ct);
        Assert.Equal(1, firstSync.Updated);

        // Simulate missing DominantColorHex in DB while cached WebP remains on disk.
        await _repository.UpdateSeriesCoverAsync(series.Id, null, null, DateTimeOffset.UtcNow, ct);

        var backfillSync = await _coverSyncService.SyncLibraryRootAsync(root, cancellationToken: ct);
        Assert.Equal(1, backfillSync.Updated);

        var reloaded = await _repository.GetSeriesByIdAsync(series.Id, ct);
        Assert.NotNull(reloaded);
        Assert.NotNull(reloaded.CoverPath);
        Assert.Matches("^#[0-9A-F]{6}$", reloaded.DominantColorHex!);
    }

    private static void CreateCbzWithPng(string archivePath, string entryName, int width, int height, SKColor color)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(color);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var zip = ZipFile.Open(archivePath, ZipArchiveMode.Create);
        var entry = zip.CreateEntry(entryName);
        using var entryStream = entry.Open();
        data.SaveTo(entryStream);
    }
}
