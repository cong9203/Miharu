using Microsoft.Data.Sqlite;
using Miharu.Core.Imaging;
using Miharu.Core.Models;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.Persistence;
using SkiaSharp;

namespace Miharu.Infrastructure.Tests;

public sealed class ReaderSettingsAndImagingTests : IDisposable
{
    private readonly string _tempDir;

    public ReaderSettingsAndImagingTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"miharu-reader-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ReaderItemSettings_PersistsIndependentlyForLocalAndSavedPixiv_AndFallsBackToNullWhenUnset()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string dbPath = Path.Combine(_tempDir, "reader-settings.db");
        var factory = new SqliteConnectionFactory($"Data Source={dbPath}");
        var initializer = new SqliteDatabaseInitializer(factory);

        // Run initializer twice to confirm v006 migration idempotency.
        await initializer.InitializeAsync(ct);
        await initializer.InitializeAsync(ct);

        var settingsRepo = new SqliteReaderSettingsRepository(factory);
        var libraryRepo = new SqliteLibraryRepository(factory);

        Guid rootId = Guid.NewGuid();
        Guid seriesId = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await libraryRepo.UpsertLibraryRootAsync(new LibraryRoot(rootId, "Manga", _tempDir, SourceType.Local, now, null), ct);
        await libraryRepo.UpsertSeriesAsync(new Series(
            seriesId, rootId, SourceType.Local, "series-a", "Series A", "Series A",
            null, null, null, null, false, null, null, now, now), ct);

        // Unset item returns null (signals Global Settings fallback)
        Assert.Null(await settingsRepo.GetReaderItemSettingsAsync(ReaderItemSourceKind.LocalSeries, seriesId.ToString("D"), ct));
        Assert.Null(await settingsRepo.GetReaderItemSettingsAsync(ReaderItemSourceKind.PixivSavedArtwork, "12345678", ct));

        var localSettings = new ReaderItemSettings(
            ReaderItemSourceKind.LocalSeries,
            seriesId.ToString("D"),
            ReadingMode.DoublePage,
            ReadingDirection.LeftToRight,
            ReaderFitPreference.FitWidth,
            OffsetFirstPage: false,
            AutoCropWhiteMargins: true,
            new ReaderColorFilterSettings(IsGrayscale: true, Brightness: 15, Saturation: -20, Contrast: 25, Sepia: 10, Hue: -45),
            now,
            PageTransition: PageTransitionMode.Smooth);

        var pixivSettings = new ReaderItemSettings(
            ReaderItemSourceKind.PixivSavedArtwork,
            "12345678",
            ReadingMode.Webtoon,
            ReadingDirection.RightToLeft,
            ReaderFitPreference.Original,
            OffsetFirstPage: true,
            AutoCropWhiteMargins: false,
            new ReaderColorFilterSettings(IsGrayscale: false, Brightness: -10, Saturation: 40, Contrast: 5, Sepia: 30, Hue: 60),
            now,
            PageTransition: PageTransitionMode.Default);

        await settingsRepo.UpsertReaderItemSettingsAsync(localSettings, ct);
        await settingsRepo.UpsertReaderItemSettingsAsync(pixivSettings, ct);

        ReaderItemSettings? loadedLocal = await settingsRepo.GetReaderItemSettingsAsync(ReaderItemSourceKind.LocalSeries, seriesId.ToString("D"), ct);
        ReaderItemSettings? loadedPixiv = await settingsRepo.GetReaderItemSettingsAsync(ReaderItemSourceKind.PixivSavedArtwork, "12345678", ct);

        Assert.NotNull(loadedLocal);
        Assert.Equal(ReadingMode.DoublePage, loadedLocal.ReadingMode);
        Assert.Equal(ReadingDirection.LeftToRight, loadedLocal.ReadingDirection);
        Assert.Equal(ReaderFitPreference.FitWidth, loadedLocal.FitMode);
        Assert.False(loadedLocal.OffsetFirstPage);
        Assert.True(loadedLocal.AutoCropWhiteMargins);
        Assert.True(loadedLocal.ColorFilter.IsGrayscale);
        Assert.Equal(15, loadedLocal.ColorFilter.Brightness);
        Assert.Equal(-45, loadedLocal.ColorFilter.Hue);
        Assert.Equal(PageTransitionMode.Smooth, loadedLocal.PageTransition);

        Assert.NotNull(loadedPixiv);
        Assert.Equal(ReadingMode.Webtoon, loadedPixiv.ReadingMode);
        Assert.Equal(ReaderFitPreference.Original, loadedPixiv.FitMode);
        Assert.Equal(PageTransitionMode.Default, loadedPixiv.PageTransition);
        Assert.False(loadedPixiv.ColorFilter.IsGrayscale);
        Assert.Equal(40, loadedPixiv.ColorFilter.Saturation);
        Assert.Equal(30, loadedPixiv.ColorFilter.Sepia);

        // Deleting the local series cleans up its per-item settings while preserving Pixiv saved settings.
        await libraryRepo.DeleteSeriesAsync(seriesId, ct);
        Assert.Null(await settingsRepo.GetReaderItemSettingsAsync(ReaderItemSourceKind.LocalSeries, seriesId.ToString("D"), ct));
        Assert.NotNull(await settingsRepo.GetReaderItemSettingsAsync(ReaderItemSourceKind.PixivSavedArtwork, "12345678", ct));
    }

    [Fact]
    public async Task LastReadState_RoundTripsAndOverwritesSingletonRow()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string dbPath = Path.Combine(_tempDir, "last-read.db");
        var factory = new SqliteConnectionFactory($"Data Source={dbPath}");
        await new SqliteDatabaseInitializer(factory).InitializeAsync(ct);

        var repo = new SqliteReaderSettingsRepository(factory);
        Assert.Null(await repo.GetLastReadStateAsync(ct));

        DateTimeOffset t1 = DateTimeOffset.UtcNow;
        await repo.UpsertLastReadStateAsync(new LastReadState(LastReadSourceType.Library, "series-1", "chapter-1", 12, t1), ct);

        LastReadState? first = await repo.GetLastReadStateAsync(ct);
        Assert.NotNull(first);
        Assert.Equal(LastReadSourceType.Library, first.SourceType);
        Assert.Equal("series-1", first.ItemKey);
        Assert.Equal("chapter-1", first.ChapterKey);
        Assert.Equal(12, first.PageIndex);

        DateTimeOffset t2 = t1.AddMinutes(5);
        await repo.UpsertLastReadStateAsync(new LastReadState(LastReadSourceType.Pixiv, "99887766", null, 3, t2), ct);

        LastReadState? second = await repo.GetLastReadStateAsync(ct);
        Assert.NotNull(second);
        Assert.Equal(LastReadSourceType.Pixiv, second.SourceType);
        Assert.Equal("99887766", second.ItemKey);
        Assert.Null(second.ChapterKey);
        Assert.Equal(3, second.PageIndex);
    }

    [Fact]
    public void SkiaColorFilterMatrix_AppliesNormalizedBrightnessContrastAndGrayscaleAccurately()
    {
        // Brightness +25 on mid-gray (128,128,128) => ~192 (verifies SkiaSharp 3.x normalized 0..1 column 5)
        SKColor brightPixel = RenderSinglePixelWithFilter(
            new SKColor(128, 128, 128, 255),
            new ReaderColorFilterSettings(Brightness: 25));
        Assert.InRange(brightPixel.Red, (byte)184, (byte)200);
        Assert.InRange(brightPixel.Green, (byte)184, (byte)200);
        Assert.InRange(brightPixel.Blue, (byte)184, (byte)200);

        // B/W grayscale on vivid red-orange (220, 60, 20) => uniform R == G == B
        SKColor bwPixel = RenderSinglePixelWithFilter(
            new SKColor(220, 60, 20, 255),
            new ReaderColorFilterSettings(IsGrayscale: true));
        Assert.Equal(bwPixel.Red, bwPixel.Green);
        Assert.Equal(bwPixel.Green, bwPixel.Blue);
        Assert.InRange(bwPixel.Red, (byte)85, (byte)100);

        // Sepia shifts neutral gray toward warm tones (R > G > B)
        SKColor sepiaPixel = RenderSinglePixelWithFilter(
            new SKColor(150, 150, 150, 255),
            new ReaderColorFilterSettings(Sepia: 100));
        Assert.True(sepiaPixel.Red > sepiaPixel.Green && sepiaPixel.Green > sepiaPixel.Blue);
    }

    [Fact]
    public void WhiteMarginCropDetector_TrimsWhiteMarginsWithPaddingAndResistsDustSpeckles()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(400, 600, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var ink = new SKPaint { Color = new SKColor(24, 24, 24) };
            // Artwork panel sits inside [60..340, 80..520]
            canvas.DrawRect(new SKRect(60, 80, 340, 520), ink);
            // Single-pixel dust speckle in top-left margin should be ignored
            canvas.DrawPoint(10, 10, ink);
        }

        SKRect crop = WhiteMarginCropDetector.DetectContentRect(bitmap);

        Assert.InRange(crop.Left, 48f, 60f);
        Assert.InRange(crop.Top, 68f, 80f);
        Assert.InRange(crop.Right, 340f, 354f);
        Assert.InRange(crop.Bottom, 520f, 534f);
    }

    [Fact]
    public void WhiteMarginCropDetector_AllWhiteOrFullBleedPage_FallsBackToFullRect()
    {
        using var whiteBitmap = new SKBitmap(new SKImageInfo(300, 400, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(whiteBitmap))
        {
            canvas.Clear(SKColors.White);
        }

        Assert.Equal(new SKRect(0, 0, 300, 400), WhiteMarginCropDetector.DetectContentRect(whiteBitmap));

        using var fullBleed = new SKBitmap(new SKImageInfo(300, 400, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(fullBleed))
        {
            canvas.Clear(new SKColor(40, 70, 110));
        }

        Assert.Equal(new SKRect(0, 0, 300, 400), WhiteMarginCropDetector.DetectContentRect(fullBleed));
    }

    private static SKColor RenderSinglePixelWithFilter(SKColor sourceColor, ReaderColorFilterSettings settings)
    {
        float[]? matrix = ColorFilterMatrixBuilder.BuildMatrix(settings);
        Assert.NotNull(matrix);

        using var srcBitmap = new SKBitmap(new SKImageInfo(4, 4, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var srcCanvas = new SKCanvas(srcBitmap))
        {
            srcCanvas.Clear(sourceColor);
        }

        using var dstBitmap = new SKBitmap(new SKImageInfo(4, 4, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var dstCanvas = new SKCanvas(dstBitmap))
        using (SKColorFilter filter = SKColorFilter.CreateColorMatrix(matrix))
        using (var paint = new SKPaint { ColorFilter = filter })
        {
            dstCanvas.Clear(SKColors.Transparent);
            dstCanvas.DrawBitmap(srcBitmap, 0, 0, paint);
        }

        return dstBitmap.GetPixel(2, 2);
    }
}
