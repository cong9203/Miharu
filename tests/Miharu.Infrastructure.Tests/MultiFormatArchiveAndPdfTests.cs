using System.Globalization;
using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;
using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Infrastructure.Archives;
using Miharu.Infrastructure.Archives.Pdf;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.Persistence;
using Miharu.Infrastructure.Scanning;
using SkiaSharp;

namespace Miharu.Infrastructure.Tests;

public sealed class MultiFormatArchiveAndPdfTests : IDisposable
{
    private readonly string _tempDir;

    public MultiFormatArchiveAndPdfTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"miharu-format-tests-{Guid.NewGuid():N}");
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

    [Theory]
    [InlineData("chapter.cbz", true, false, true)]
    [InlineData("chapter.zip", true, false, true)]
    [InlineData("chapter.cbr", true, false, true)]
    [InlineData("chapter.cb7", true, false, true)]
    [InlineData("volume.pdf", false, true, true)]
    [InlineData("notes.txt", false, false, false)]
    public void ExtensionDetection_RecognizesCbzZipCbrCb7AndPdf(
        string fileName,
        bool expectedArchive,
        bool expectedPdf,
        bool expectedChapterFile)
    {
        Assert.Equal(expectedArchive, LocalArchiveReader.IsSupportedArchive(fileName));
        Assert.Equal(expectedPdf, LocalArchiveReader.IsSupportedPdf(fileName));
        Assert.Equal(expectedChapterFile, LocalArchiveReader.IsSupportedChapterFile(fileName));
    }

    [Fact]
    public void DetectFormat_UsesMagicBytesForMisnamedArchivesAndRecognizesRarAndSevenZipHeaders()
    {
        // A real ZIP file renamed to .cbr should be detected as Zip and read seamlessly.
        string misnamedCbr = Path.Combine(_tempDir, "renamed.cbr");
        using (var zip = ZipFile.Open(misnamedCbr, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("001.png");
            using Stream s = entry.Open();
            byte[] png = CreateMinimalPngBytes(new SKColor(45, 130, 210));
            s.Write(png);
        }

        Assert.Equal(LocalArchiveFormat.Zip, LocalArchiveReader.DetectFormat(misnamedCbr));

        var reader = new LocalArchiveReader();
        ArchiveInspectionResult inspected = reader.Inspect(misnamedCbr);
        Assert.Single(inspected.Pages);
        Assert.Equal("001.png", inspected.Pages[0].Name);

        // RAR5 magic bytes detected as Rar
        string rarHeaderFile = Path.Combine(_tempDir, "sample.cbr");
        File.WriteAllBytes(rarHeaderFile, [0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x01, 0x00]);
        Assert.Equal(LocalArchiveFormat.Rar, LocalArchiveReader.DetectFormat(rarHeaderFile));

        // 7-Zip magic bytes detected as SevenZip
        string sevenZipHeaderFile = Path.Combine(_tempDir, "sample.cb7");
        File.WriteAllBytes(sevenZipHeaderFile, [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0x00, 0x04]);
        Assert.Equal(LocalArchiveFormat.SevenZip, LocalArchiveReader.DetectFormat(sevenZipHeaderFile));
    }

    [Fact]
    public async Task PdfPipeline_InspectsRendersDirectSkiaBitmapScansLibraryAndGeneratesCover()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string rootDir = Path.Combine(_tempDir, "Library");
        string seriesDir = Path.Combine(rootDir, "Sample PDF Manga");
        Directory.CreateDirectory(seriesDir);

        string pdfPath = Path.Combine(seriesDir, "Volume 01.pdf");
        WriteTwoPageColoredPdf(pdfPath);

        Assert.Equal(LocalArchiveFormat.Pdf, LocalArchiveReader.DetectFormat(pdfPath));

        // 1. Direct PDFium inspection & rendering
        IReadOnlyList<PageEntry> directPages = PdfDocumentReader.InspectPages(pdfPath);
        Assert.Equal(2, directPages.Count);

        var chapter = new Chapter(
            Guid.NewGuid(),
            Guid.NewGuid(),
            SourceType.Local,
            "Volume 01.pdf",
            "Volume 01",
            null,
            1,
            null,
            "Volume 01",
            ChapterStorageType.Pdf,
            pdfPath,
            2,
            new FileInfo(pdfPath).Length,
            DateTimeOffset.UtcNow,
            null, null, null, null,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        var source = new LocalMangaSource();
        IPageProvider provider = source.CreatePageProvider(chapter);
        using (provider as IDisposable)
        {
            IReadOnlyList<PageEntry> pages = await provider.GetPagesAsync(ct);
            Assert.Equal(2, pages.Count);

            var directProvider = Assert.IsAssignableFrom<IDirectSkiaPageProvider>(provider);
            using SKBitmap page0 = await directProvider.RenderPageBitmapAsync(pages[0], maxWidth: 400, maxHeight: 600, cancellationToken: ct);
            Assert.True(page0.Width > 0 && page0.Height > 0);
            // Page 1 has a solid red rectangle drawn in the center
            SKColor center0 = page0.GetPixel(page0.Width / 2, page0.Height / 2);
            Assert.True(center0.Red > 200 && center0.Blue < 60, $"Expected red fill on PDF page 1, got {center0}");

            using SKBitmap page1 = await directProvider.RenderPageBitmapAsync(pages[1], maxWidth: 400, maxHeight: 600, cancellationToken: ct);
            // Page 2 has a solid blue rectangle drawn in the center
            SKColor center1 = page1.GetPixel(page1.Width / 2, page1.Height / 2);
            Assert.True(center1.Blue > 200 && center1.Red < 60, $"Expected blue fill on PDF page 2, got {center1}");

            await using Stream pngStream = await provider.OpenPageStreamAsync(pages[0], ct);
            Assert.True(pngStream.Length > 0);
        }

        // 2. Full LocalLibraryScanner + SkiaCoverPipeline integration
        string dbPath = Path.Combine(_tempDir, "pdf-library.db");
        var factory = new SqliteConnectionFactory($"Data Source={dbPath}");
        await new SqliteDatabaseInitializer(factory).InitializeAsync(ct);
        var repo = new SqliteLibraryRepository(factory);

        var root = new LibraryRoot(Guid.NewGuid(), "Root", rootDir, SourceType.Local, DateTimeOffset.UtcNow, null);
        await repo.UpsertLibraryRootAsync(root, ct);

        var scanner = new LocalLibraryScanner(repo);
        ScanResult scanResult = await scanner.ScanAsync(root, ct);
        Assert.Equal(1, scanResult.SeriesAdded);
        Assert.Equal(1, scanResult.ChaptersAdded);

        IReadOnlyList<Series> allSeries = await repo.GetAllSeriesAsync(ct);
        Series indexedSeries = Assert.Single(allSeries);
        IReadOnlyList<Chapter> chapters = await repo.GetChaptersBySeriesAsync(indexedSeries.Id, ct);
        Chapter indexedChapter = Assert.Single(chapters);
        Assert.Equal(ChapterStorageType.Pdf, indexedChapter.StorageType);
        Assert.Equal(2, indexedChapter.PageCount);

        var cachePaths = new TestCachePathProvider(Path.Combine(_tempDir, "covers"));
        var coverPipeline = new SkiaCoverPipeline(cachePaths, source);
        CoverMetadataResult? cover = await coverPipeline.GenerateOrGetCoverAsync(indexedSeries, seriesDir, chapters, cancellationToken: ct);
        Assert.NotNull(cover);
        Assert.True(File.Exists(cover.CoverPath));
        Assert.StartsWith("#", cover.DominantColorHex, StringComparison.Ordinal);
    }

    [Fact]
    public void LocalPageProvider_TryOpenCachedPageStream_ReturnsFalseWhenUncachedWithoutThrowing()
    {
        string zipPath = Path.Combine(_tempDir, "probe.cbz");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            ZipArchiveEntry entry = archive.CreateEntry("001.png");
            using Stream s = entry.Open();
            byte[] png = CreateMinimalPngBytes(SKColors.Green);
            s.Write(png, 0, png.Length);
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        var chapter = new Chapter(
            Id: Guid.NewGuid(),
            SeriesId: Guid.NewGuid(),
            SourceType: SourceType.Local,
            ExternalId: "probe",
            Title: "Probe",
            VolumeName: null,
            VolumeNumber: null,
            ChapterNumber: null,
            SortKey: "0000",
            StorageType: ChapterStorageType.Archive,
            SourcePath: zipPath,
            PageCount: 1,
            FileSizeBytes: new FileInfo(zipPath).Length,
            FileModifiedAtUtc: now,
            Summary: null,
            Writer: null,
            Penciller: null,
            Tags: null,
            CreatedAtUtc: now,
            UpdatedAtUtc: now);

        using var provider = new LocalPageProvider(chapter, new LocalArchiveReader());
        Assert.False(provider.IsSequentialSolidArchive);
        Assert.False(provider.TryOpenCachedPageStream(new PageEntry(0, "001.png", "001.png"), out Stream? stream));
        Assert.Null(stream);
    }

    [Fact]
    public void SolidArchiveSession_TryGetCachedEntryStream_NeverTouchesDiskWhenUncachedAndHitsWhenCached()
    {
        string missingPath = Path.Combine(_tempDir, "does-not-exist.cb7");
        using var session = new SolidArchiveSession(
            missingPath,
            LocalArchiveFormat.SevenZip,
            ArchiveSecurityOptions.Default,
            maxCacheBytes: 16L * 1024 * 1024);

        // Uncached lookup must return false without attempting to open/advance the archive.
        Assert.False(session.TryGetCachedEntryStream("001.png", out Stream? miss));
        Assert.Null(miss);

        byte[] expected = [1, 2, 3, 4, 5];
        session.StoreEntryForTests("001.png", expected);

        Assert.True(session.TryGetCachedEntryStream("001.png", out Stream? hit));
        Assert.NotNull(hit);
        using (hit)
        using (var ms = new MemoryStream())
        {
            hit.CopyTo(ms);
            Assert.Equal(expected, ms.ToArray());
        }
    }

    private static byte[] CreateMinimalPngBytes(SKColor color)
    {
        using var bmp = new SKBitmap(new SKImageInfo(8, 8, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(color);
        }

        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>
    /// Writes a standards-compliant 2-page PDF 1.4 file (200x300 pt) with a red fill on page 1
    /// and a blue fill on page 2, complete with exact byte-offset xref table.
    /// </summary>
    private static void WriteTwoPageColoredPdf(string path)
    {
        string content1 = "1 0 0 rg 0 0 200 300 re f\n";
        string content2 = "0 0 1 rg 0 0 200 300 re f\n";

        string[] objects =
        [
            "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n",
            "2 0 obj\n<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>\nendobj\n",
            "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 5 0 R >>\nendobj\n",
            "4 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 6 0 R >>\nendobj\n",
            $"5 0 obj\n<< /Length {Encoding.ASCII.GetByteCount(content1)} >>\nstream\n{content1}endstream\nendobj\n",
            $"6 0 obj\n<< /Length {Encoding.ASCII.GetByteCount(content2)} >>\nstream\n{content2}endstream\nendobj\n"
        ];

        using var ms = new MemoryStream();
        void WriteAscii(string text)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            ms.Write(bytes, 0, bytes.Length);
        }

        WriteAscii("%PDF-1.4\n");
        var offsets = new long[objects.Length];
        for (int i = 0; i < objects.Length; i++)
        {
            offsets[i] = ms.Position;
            WriteAscii(objects[i]);
        }

        long xrefOffset = ms.Position;
        WriteAscii($"xref\n0 {objects.Length + 1}\n");
        WriteAscii("0000000000 65535 f \n");
        foreach (long offset in offsets)
        {
            WriteAscii(string.Format(CultureInfo.InvariantCulture, "{0:D10} 00000 n \n", offset));
        }

        WriteAscii($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");
        File.WriteAllBytes(path, ms.ToArray());
    }

    private sealed class TestCachePathProvider(string dir) : ICachePathProvider
    {
        public StorageMode Mode => StorageMode.Portable;
        public string CoverCacheDirectory => dir;
    }
}
