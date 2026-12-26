using System.IO.Compression;
using Miharu.Core.Models;
using Miharu.Infrastructure.Archives;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.Persistence;
using SkiaSharp;

namespace Miharu.Infrastructure.Tests;

public sealed class SkiaCoverPipelineTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _cacheDir;
    private readonly string _libraryDir;
    private readonly SkiaCoverPipeline _pipeline;

    public SkiaCoverPipelineTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"miharu-cover-tests-{Guid.NewGuid():N}");
        _cacheDir = Path.Combine(_tempDir, "cache", "covers");
        _libraryDir = Path.Combine(_tempDir, "library");
        Directory.CreateDirectory(_libraryDir);

        var cachePathProvider = DefaultCachePathProvider.ForDirectory(_cacheDir);
        _pipeline = new SkiaCoverPipeline(cachePathProvider, new LocalMangaSource());
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData(1600, 2400, 400, 600)]
    [InlineData(1600, 800, 400, 200)]
    [InlineData(200, 300, 200, 300)]
    public async ValueTask GenerateCoverFromStreamAsync_EncodesAspectPreservingWebpWithoutTempFiles(
        int srcWidth,
        int srcHeight,
        int expectedWidth,
        int expectedHeight)
    {
        var seriesId = Guid.NewGuid();
        using var stream = CreateEncodedImageStream(srcWidth, srcHeight, new SKColor(60, 120, 220), SKEncodedImageFormat.Png);

        var result = await _pipeline.GenerateCoverFromStreamAsync(seriesId, stream, TestContext.Current.CancellationToken);

        Assert.True(File.Exists(result.CoverPath));
        Assert.EndsWith(".webp", result.CoverPath, StringComparison.OrdinalIgnoreCase);
        Assert.Matches("^#[0-9A-F]{6}$", result.DominantColorHex);
        Assert.Empty(Directory.EnumerateFiles(_cacheDir, "*.tmp"));

        using var fileStream = File.OpenRead(result.CoverPath);
        using var codec = SKCodec.Create(fileStream);
        Assert.NotNull(codec);
        Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);
        Assert.Equal(expectedWidth, codec.Info.Width);
        Assert.Equal(expectedHeight, codec.Info.Height);
    }

    [Fact]
    public async ValueTask GenerateOrGetCoverAsync_PrefersExplicitCoverOverArchivePageZero()
    {
        var ct = TestContext.Current.CancellationToken;
        var seriesDir = Path.Combine(_libraryDir, "ExplicitSeries");
        Directory.CreateDirectory(seriesDir);

        // Explicit green cover.png should beat red page 0 inside Ch 1.cbz.
        await WriteEncodedImageFileAsync(Path.Combine(seriesDir, "cover.png"), 500, 750, new SKColor(25, 195, 70), SKEncodedImageFormat.Png, ct);

        var archivePath = Path.Combine(seriesDir, "Ch 1.cbz");
        CreateCbzWithImage(archivePath, "01.jpg", 500, 750, new SKColor(225, 35, 35), SKEncodedImageFormat.Jpeg);

        var now = DateTimeOffset.UtcNow;
        var series = CreateSeries(Guid.NewGuid(), "ExplicitSeries", dominantColorHex: null, now);
        var chapter = new Chapter(
            Guid.NewGuid(), series.Id, SourceType.Local, "Ch 1.cbz", "Ch 1",
            null, null, 1, "Ch 1", ChapterStorageType.Archive, archivePath,
            1, 0, now, null, null, null, null, now, now);

        var result = await _pipeline.GenerateOrGetCoverAsync(series, seriesDir, [chapter], cancellationToken: ct);

        Assert.NotNull(result);
        var color = SKColor.Parse(result.DominantColorHex);
        Assert.True(color.Green > color.Red && color.Green > color.Blue, $"Expected green from cover.png, got {result.DominantColorHex}");
    }

    [Fact]
    public async ValueTask GenerateOrGetCoverAsync_CacheHitWithNullDominantColor_ExtractsColorFromCachedWebp()
    {
        var ct = TestContext.Current.CancellationToken;
        var seriesId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        // Seed cached WebP directly with a vibrant blue image.
        using (var seedStream = CreateEncodedImageStream(320, 480, new SKColor(30, 100, 235), SKEncodedImageFormat.Webp))
        {
            await _pipeline.GenerateCoverFromStreamAsync(seriesId, seedStream, ct);
        }

        // Series has null DominantColorHex and no source chapters/directory.
        var series = CreateSeries(seriesId, "CachedSeries", dominantColorHex: null, now);

        var result = await _pipeline.GenerateOrGetCoverAsync(series, seriesDirectoryPath: null, chapters: [], forceRegenerate: false, ct);

        Assert.NotNull(result);
        Assert.Equal(_pipeline.GetExpectedCoverPath(seriesId), result.CoverPath);
        Assert.Matches("^#[0-9A-F]{6}$", result.DominantColorHex);

        var color = SKColor.Parse(result.DominantColorHex);
        Assert.True(color.Blue > color.Red && color.Blue > color.Green, $"Expected blue from cached WebP, got {result.DominantColorHex}");
    }

    [Fact]
    public async ValueTask GenerateOrGetCoverAsync_CacheHitWithExistingDominantColor_ReusesWithoutRewriting()
    {
        var ct = TestContext.Current.CancellationToken;
        var seriesId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        using var seedStream = CreateEncodedImageStream(300, 450, new SKColor(220, 80, 40), SKEncodedImageFormat.Png);
        var initial = await _pipeline.GenerateCoverFromStreamAsync(seriesId, seedStream, ct);
        var initialWriteUtc = File.GetLastWriteTimeUtc(initial.CoverPath);

        var series = CreateSeries(seriesId, "CachedSeries", dominantColorHex: "#123456", now);
        var hit = await _pipeline.GenerateOrGetCoverAsync(series, seriesDirectoryPath: null, chapters: [], forceRegenerate: false, ct);

        Assert.NotNull(hit);
        Assert.Equal(initial.CoverPath, hit.CoverPath);
        Assert.Equal("#123456", hit.DominantColorHex);
        Assert.Equal(initialWriteUtc, File.GetLastWriteTimeUtc(initial.CoverPath));
    }

    [Fact]
    public void DefaultCachePathProvider_SupportsInstalledAndPortableModes()
    {
        var appBase = Path.Combine(_tempDir, "app");
        var localAppData = Path.Combine(_tempDir, "localappdata");
        Directory.CreateDirectory(appBase);

        var installed = DefaultCachePathProvider.Create(appBaseDirectory: appBase, localAppDataDirectory: localAppData);
        Assert.Equal(StorageMode.Installed, installed.Mode);
        Assert.Equal(Path.Combine(localAppData, "Miharu", "cache", "covers"), installed.CoverCacheDirectory);

        File.WriteAllText(Path.Combine(appBase, DefaultDatabasePathProvider.PortableMarkerFileName), string.Empty);
        var portable = DefaultCachePathProvider.Create(appBaseDirectory: appBase, localAppDataDirectory: localAppData);
        Assert.Equal(StorageMode.Portable, portable.Mode);
        Assert.Equal(Path.Combine(appBase, "data", "cache", "covers"), portable.CoverCacheDirectory);
    }

    private static Series CreateSeries(Guid id, string externalId, string? dominantColorHex, DateTimeOffset now) => new(
        id, Guid.NewGuid(), SourceType.Local, externalId, externalId, externalId,
        null, null, null, null, null, dominantColorHex, false, null, null, now, now);

    private static MemoryStream CreateEncodedImageStream(int width, int height, SKColor color, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(color);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        var ms = new MemoryStream();
        data.SaveTo(ms);
        ms.Position = 0;
        return ms;
    }

    private static async Task WriteEncodedImageFileAsync(
        string path,
        int width,
        int height,
        SKColor color,
        SKEncodedImageFormat format,
        CancellationToken cancellationToken)
    {
        using var ms = CreateEncodedImageStream(width, height, color, format);
        await using var fs = File.Create(path);
        await ms.CopyToAsync(fs, cancellationToken);
    }

    private static void CreateCbzWithImage(string archivePath, string entryName, int width, int height, SKColor color, SKEncodedImageFormat format)
    {
        using var zip = ZipFile.Open(archivePath, ZipArchiveMode.Create);
        var entry = zip.CreateEntry(entryName);
        using var entryStream = entry.Open();
        using var imageStream = CreateEncodedImageStream(width, height, color, format);
        imageStream.CopyTo(entryStream);
    }
}
