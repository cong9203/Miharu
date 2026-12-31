using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Miharu.Core.Models;
using Miharu.Infrastructure.Archives;
using Miharu.Infrastructure.Metadata;

namespace Miharu.Infrastructure.Tests;

public sealed class ComicInfoXmlWriterTests : IDisposable
{
    private readonly string _tempDir;

    public ComicInfoXmlWriterTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"miharu-comicinfo-writer-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async ValueTask WriteSeriesMetadataAsync_DedicatedFolderSeries_WritesFolderComicInfoAndPreservesUnknownElements()
    {
        var ct = TestContext.Current.CancellationToken;
        string rootDir = Path.Combine(_tempDir, "Library");
        string seriesDir = Path.Combine(rootDir, "MySeries");
        Directory.CreateDirectory(seriesDir);

        string cbzPath = Path.Combine(seriesDir, "Ch01.cbz");
        CreateTestCbz(cbzPath, includeComicInfo: false);

        string existingXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <ComicInfo xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <Title>Old Title</Title>
              <Publisher>Test Publisher</Publisher>
              <Summary>Keep this summary intact.</Summary>
              <Web>https://example.org/series</Web>
              <PageCount>42</PageCount>
              <Pages>
                <Page Image="0" Type="FrontCover" />
              </Pages>
            </ComicInfo>
            """;
        await File.WriteAllTextAsync(Path.Combine(seriesDir, "ComicInfo.xml"), existingXml, Encoding.UTF8, ct);

        Series series = CreateSeries("MySeries", "Updated Title", "Franchise Name", "Writer A, Writer B", 2025, "Action, Drama", "Alice, Bob");
        var chapter = CreateChapter(series.Id, cbzPath);

        var writer = new ComicInfoXmlWriter();
        ComicInfoBatchWriteResult result = await writer.WriteSeriesMetadataAsync(
            [new ComicInfoWriteTarget(series, seriesDir, [chapter], rootDir)], ct);

        Assert.Equal(1, result.UpdatedCount);
        Assert.False(result.HasAnyFailure);

        // Verify folder XML exists, parses back cleanly, and preserves unknown elements.
        string xmlPath = Path.Combine(seriesDir, "ComicInfo.xml");
        Assert.True(File.Exists(xmlPath));

        string written = await File.ReadAllTextAsync(xmlPath, Encoding.UTF8, ct);
        XDocument doc = XDocument.Parse(written);
        Assert.Equal("Test Publisher", doc.Root?.Element("Publisher")?.Value);
        Assert.Equal("Keep this summary intact.", doc.Root?.Element("Summary")?.Value);
        Assert.Equal("https://example.org/series", doc.Root?.Element("Web")?.Value);
        Assert.Equal("42", doc.Root?.Element("PageCount")?.Value);
        Assert.NotNull(doc.Root?.Element("Pages")?.Element("Page"));

        var parser = new ComicInfoXmlParser();
        await using var fs = File.OpenRead(xmlPath);
        ComicInfoMetadata? parsed = parser.Parse(fs);
        Assert.NotNull(parsed);
        Assert.Equal("Updated Title", parsed.Title);
        Assert.Equal("Franchise Name", parsed.Series);
        Assert.Equal("Writer A, Writer B", parsed.Writer);
        Assert.Equal(2025, parsed.Year);
        Assert.Equal("Action, Drama", parsed.Tags);
        Assert.Equal("Alice, Bob", parsed.Characters);

        // Ensure multi-CBZ / dedicated folder series did NOT unnecessarily rewrite inner CBZ.
        using var zip = ZipFile.OpenRead(cbzPath);
        Assert.Null(zip.GetEntry("ComicInfo.xml"));
        Assert.Empty(Directory.GetFiles(seriesDir, "*.miharu.tmp"));
    }

    [Fact]
    public async ValueTask WriteSeriesMetadataAsync_StandaloneCbz_RewritesArchiveAtomicallyAndPreservesEntries()
    {
        var ct = TestContext.Current.CancellationToken;
        string rootDir = Path.Combine(_tempDir, "SharedRoot");
        Directory.CreateDirectory(rootDir);

        string cbzPath = Path.Combine(rootDir, "Standalone.cbz");
        CreateTestCbz(cbzPath, includeComicInfo: true);

        Series series = CreateSeries("Standalone.cbz", "Standalone Manga", "Standalone Series", "Solo Author", 2023, "Sci-Fi", "Zero");
        var chapter = CreateChapter(series.Id, cbzPath);

        var writer = new ComicInfoXmlWriter();
        ComicInfoBatchWriteResult result = await writer.WriteSeriesMetadataAsync(
            [new ComicInfoWriteTarget(series, cbzPath, [chapter], rootDir)], ct);

        Assert.Equal(1, result.UpdatedCount);
        Assert.False(result.HasAnyFailure);

        // Must NOT drop a loose ComicInfo.xml in shared root folder.
        Assert.False(File.Exists(Path.Combine(rootDir, "ComicInfo.xml")));
        Assert.Empty(Directory.GetFiles(rootDir, "*.miharu.tmp"));

        using var zip = ZipFile.OpenRead(cbzPath);
        Assert.NotNull(zip.GetEntry("001.jpg"));
        Assert.Single(zip.Entries, static e => string.Equals(e.FullName, "ComicInfo.xml", StringComparison.OrdinalIgnoreCase));

        ZipArchiveEntry infoEntry = zip.Entries.First(static e => string.Equals(e.FullName, "ComicInfo.xml", StringComparison.OrdinalIgnoreCase));
        using var stream = infoEntry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        string xml = await reader.ReadToEndAsync(ct);

        XDocument doc = XDocument.Parse(xml);
        Assert.Equal("Original Publisher", doc.Root?.Element("Publisher")?.Value);
        Assert.Equal("Standalone Manga", doc.Root?.Element("Title")?.Value);
        Assert.Equal("Standalone Series", doc.Root?.Element("Series")?.Value);
        Assert.Equal("Solo Author", doc.Root?.Element("Writer")?.Value);
        Assert.Equal("2023", doc.Root?.Element("Year")?.Value);
        Assert.Equal("Sci-Fi", doc.Root?.Element("Tags")?.Value);
        Assert.Equal("Zero", doc.Root?.Element("Characters")?.Value);
    }

    [Fact]
    public async ValueTask WriteSeriesMetadataAsync_UnsupportedFormats_SkipSafelyAndFormatSummary()
    {
        var ct = TestContext.Current.CancellationToken;
        string rootDir = Path.Combine(_tempDir, "MixedRoot");
        Directory.CreateDirectory(rootDir);

        string cbrPath = Path.Combine(rootDir, "Book.cbr");
        string cb7Path = Path.Combine(rootDir, "Book.cb7");
        string pdfPath = Path.Combine(rootDir, "Book.pdf");
        string folderDir = Path.Combine(rootDir, "FolderSeries");
        Directory.CreateDirectory(folderDir);

        await File.WriteAllTextAsync(cbrPath, "cbr-stub", ct);
        await File.WriteAllTextAsync(cb7Path, "cb7-stub", ct);
        await File.WriteAllTextAsync(pdfPath, "pdf-stub", ct);

        Series sFolder = CreateSeries("FolderSeries", "Folder Series", null, null, null, null, null);
        Series sCbr = CreateSeries("Book.cbr", "CBR Book", null, null, null, null, null);
        Series sCb7 = CreateSeries("Book.cb7", "CB7 Book", null, null, null, null, null);
        Series sPdf = CreateSeries("Book.pdf", "PDF Book", null, null, null, null, null);

        var writer = new ComicInfoXmlWriter();
        ComicInfoBatchWriteResult result = await writer.WriteSeriesMetadataAsync(
        [
            new ComicInfoWriteTarget(sFolder, folderDir, [], rootDir),
            new ComicInfoWriteTarget(sCbr, cbrPath, [CreateChapter(sCbr.Id, cbrPath)], rootDir),
            new ComicInfoWriteTarget(sCb7, cb7Path, [CreateChapter(sCb7.Id, cb7Path)], rootDir),
            new ComicInfoWriteTarget(sPdf, pdfPath, [CreateChapter(sPdf.Id, pdfPath)], rootDir)
        ], ct);

        Assert.Equal(1, result.UpdatedCount);
        Assert.Equal(3, result.SkippedUnsupportedCount);
        Assert.False(result.HasAnyFailure);
        Assert.Equal("Updated ComicInfo.xml for 1 item (3 skipped: unsupported format).", result.FormatSummary());
    }

    [Fact]
    public async ValueTask WriteSeriesMetadataAsync_MalformedExistingXmlAndControlChars_RecoversAndSanitizes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string rootDir = Path.Combine(_tempDir, "RecoveryRoot");
        string seriesDir = Path.Combine(rootDir, "BadXmlSeries");
        Directory.CreateDirectory(seriesDir);

        await File.WriteAllTextAsync(Path.Combine(seriesDir, "ComicInfo.xml"), "<ComicInfo><Broken", Encoding.UTF8, ct);

        Series series = CreateSeries("BadXmlSeries", "Clean\u0001Title\u000B", "Series\u0008Name", "Author\u000C", 2026, "Tag\u0002One", "Char\u001F");
        var writer = new ComicInfoXmlWriter();
        ComicInfoBatchWriteResult result = await writer.WriteSeriesMetadataAsync(
            [new ComicInfoWriteTarget(series, seriesDir, [], rootDir)], ct);

        Assert.Equal(1, result.UpdatedCount);
        Assert.False(result.HasAnyFailure);

        string written = await File.ReadAllTextAsync(Path.Combine(seriesDir, "ComicInfo.xml"), Encoding.UTF8, ct);
        XDocument doc = XDocument.Parse(written);
        Assert.Equal("CleanTitle", doc.Root?.Element("Title")?.Value);
        Assert.Equal("SeriesName", doc.Root?.Element("Series")?.Value);
        Assert.Equal("Author", doc.Root?.Element("Writer")?.Value);
        Assert.Equal("TagOne", doc.Root?.Element("Tags")?.Value);
        Assert.Equal("Char", doc.Root?.Element("Characters")?.Value);
    }

    [Fact]
    public void WriteToArchive_RejectsTraversalEntryAndCleansUpTempFile()
    {
        string cbzPath = Path.Combine(_tempDir, "Traversal.cbz");
        using (var fs = File.Create(cbzPath))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            ZipArchiveEntry bad = zip.CreateEntry("../evil.jpg", CompressionLevel.NoCompression);
            using var s = bad.Open();
            s.Write([0xFF, 0xD8, 0xFF, 0xD9]);
        }

        Series series = CreateSeries("Traversal.cbz", "Evil", null, null, null, null, null);
        Assert.Throws<ArchiveSecurityException>(() =>
            ComicInfoXmlWriter.WriteToArchive(cbzPath, series, TestContext.Current.CancellationToken));
        Assert.Empty(Directory.GetFiles(_tempDir, "*.miharu.tmp"));
    }

    [Fact]
    public async ValueTask WriteSeriesMetadataAsync_MissingPathAndPreCanceledToken_BehaveSafely()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string rootDir = Path.Combine(_tempDir, "MissingRoot");
        Directory.CreateDirectory(rootDir);
        string missingPath = Path.Combine(rootDir, "DoesNotExist.cbz");
        Series missingSeries = CreateSeries("DoesNotExist.cbz", "Missing", null, null, null, null, null);

        var writer = new ComicInfoXmlWriter();
        ComicInfoBatchWriteResult missingResult = await writer.WriteSeriesMetadataAsync(
            [new ComicInfoWriteTarget(missingSeries, missingPath, [], rootDir)], ct);

        Assert.Equal(0, missingResult.UpdatedCount);
        Assert.Equal(1, missingResult.SkippedMissingCount);

        using var canceledCts = new CancellationTokenSource();
        canceledCts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            writer.WriteSeriesMetadataAsync([new ComicInfoWriteTarget(missingSeries, missingPath, [], rootDir)], canceledCts.Token));
    }

    private static void CreateTestCbz(string path, bool includeComicInfo)
    {
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);

        ZipArchiveEntry img = zip.CreateEntry("001.jpg", CompressionLevel.NoCompression);
        using (var s = img.Open())
        {
            byte[] fakeJpg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46];
            s.Write(fakeJpg, 0, fakeJpg.Length);
        }

        if (includeComicInfo)
        {
            // Intentionally lowercase filename to test case-insensitive replacement.
            ZipArchiveEntry info = zip.CreateEntry("comicinfo.xml", CompressionLevel.Optimal);
            using var s = info.Open();
            byte[] bytes = Encoding.UTF8.GetBytes("<ComicInfo><Title>Old</Title><Publisher>Original Publisher</Publisher></ComicInfo>");
            s.Write(bytes, 0, bytes.Length);
        }
    }

    private static Series CreateSeries(
        string externalId,
        string title,
        string? seriesName,
        string? author,
        int? year,
        string? tags,
        string? characters)
    {
        var now = DateTimeOffset.UtcNow;
        return new Series(
            Guid.NewGuid(), Guid.NewGuid(), SourceType.Local, externalId, title, title,
            author, tags, null, null, false, null, null, now, now, year, characters, true, seriesName);
    }

    private static Chapter CreateChapter(Guid seriesId, string sourcePath)
    {
        var now = DateTimeOffset.UtcNow;
        return new Chapter(
            Guid.NewGuid(), seriesId, SourceType.Local, Path.GetFileName(sourcePath),
            Path.GetFileNameWithoutExtension(sourcePath), null, null, 1, "0001",
            ChapterStorageType.Archive, sourcePath, 1, 100, now, null, null, null, null, now, now);
    }
}
