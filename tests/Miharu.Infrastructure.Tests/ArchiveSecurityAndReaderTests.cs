using System.IO.Compression;
using System.Text;
using Miharu.Core.Models;
using Miharu.Infrastructure.Archives;
using Miharu.Infrastructure.Metadata;

namespace Miharu.Infrastructure.Tests;

public sealed class ArchiveSecurityAndReaderTests : IDisposable
{
    private readonly string _tempDir;

    public ArchiveSecurityAndReaderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"miharu-archive-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("../evil.jpg")]
    [InlineData("sub/../../evil.jpg")]
    [InlineData("..\\evil.jpg")]
    [InlineData("/absolute/page.jpg")]
    [InlineData("\\absolute\\page.jpg")]
    [InlineData("C:/windows/page.jpg")]
    [InlineData("C:relative.jpg")]
    [InlineData("stream.jpg:ads")]
    [InlineData("bad\0name.jpg")]
    [InlineData("bad<name>.jpg")]
    [InlineData("")]
    public void ValidateEntryPath_UnsafePaths_ThrowsArchiveSecurityException(string unsafePath)
    {
        Assert.Throws<ArchiveSecurityException>(() => ArchiveSecurityGuard.ValidateEntryPath(unsafePath));
    }

    [Theory]
    [InlineData("001.jpg", "001.jpg")]
    [InlineData("Chapter 1/page_02.png", "Chapter 1/page_02.png")]
    [InlineData("sub\\page_03.webp", "sub/page_03.webp")]
    public void ValidateEntryPath_SafePaths_ReturnsNormalizedForwardSlashPath(string input, string expected)
    {
        Assert.Equal(expected, ArchiveSecurityGuard.ValidateEntryPath(input));
    }

    [Fact]
    public void Inspect_ArchiveWithTraversalEntry_ThrowsArchiveSecurityException()
    {
        var archivePath = Path.Combine(_tempDir, "traversal.cbz");
        using (var zip = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("../escape.jpg");
            using var stream = entry.Open();
            stream.Write([1, 2, 3, 4]);
        }

        var reader = new LocalArchiveReader();
        Assert.Throws<ArchiveSecurityException>(() => reader.Inspect(archivePath));
    }

    [Fact]
    public void Inspect_ArchiveExceedingCompressionRatio_ThrowsArchiveSecurityException()
    {
        var archivePath = Path.Combine(_tempDir, "bomb.cbz");
        using (var zip = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("bomb.jpg", CompressionLevel.SmallestSize);
            using var stream = entry.Open();
            var zeros = new byte[2 * 1024 * 1024];
            stream.Write(zeros);
        }

        var options = new ArchiveSecurityOptions
        {
            MaxEntryUncompressedBytes = 10 * 1024 * 1024,
            CompressionRatioCheckThresholdBytes = 256 * 1024,
            MaxCompressionRatio = 50.0
        };

        var reader = new LocalArchiveReader(options);
        Assert.Throws<ArchiveSecurityException>(() => reader.Inspect(archivePath));
    }

    [Fact]
    public void BoundedReadStream_ExceedingLimit_ThrowsArchiveSecurityException()
    {
        var payload = new byte[4096];
        using var inner = new MemoryStream(payload);
        using var bounded = new BoundedReadStream(inner, maxBytes: 1024, entryName: "spoofed.jpg");

        var buffer = new byte[2048];
        Assert.Throws<ArchiveSecurityException>(() => bounded.Read(buffer, 0, buffer.Length));
    }

    [Fact]
    public void Inspect_ValidArchive_IgnoresMacOsMetadataSortsNaturallyAndReadsComicInfo()
    {
        var archivePath = Path.Combine(_tempDir, "valid.cbz");
        using (var zip = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            AddTextEntry(zip, "__MACOSX/._page_1.jpg", "junk");
            AddTextEntry(zip, "page_10.jpg", "p10");
            AddTextEntry(zip, "page_2.png", "p2");
            AddTextEntry(zip, "page_001.webp", "p1");
            AddTextEntry(zip, "notes.txt", "ignored");
            AddTextEntry(zip, "ComicInfo.xml", "<ComicInfo><Title>Pilot</Title><Number>1</Number></ComicInfo>");
        }

        var reader = new LocalArchiveReader();
        var result = reader.Inspect(archivePath, new ComicInfoXmlParser());

        Assert.Equal(3, result.Pages.Count);
        Assert.Equal(["page_001.webp", "page_2.png", "page_10.jpg"], result.Pages.Select(static p => p.Name).ToArray());
        Assert.NotNull(result.Metadata);
        Assert.Equal("Pilot", result.Metadata.Title);
        Assert.Equal("1", result.Metadata.Number);
    }

    [Fact]
    public async ValueTask LocalPageProvider_ReadsFromArchiveAndDirectoryWithNaturalOrder()
    {
        var archivePath = Path.Combine(_tempDir, "sample.cbz");
        using (var zip = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            AddTextEntry(zip, "10.jpg", "ten");
            AddTextEntry(zip, "2.jpg", "two");
        }

        var chapterDir = Path.Combine(_tempDir, "folder_chapter");
        Directory.CreateDirectory(chapterDir);
        await File.WriteAllBytesAsync(Path.Combine(chapterDir, "10.png"), Encoding.UTF8.GetBytes("ten"), TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(Path.Combine(chapterDir, "2.png"), Encoding.UTF8.GetBytes("two"), TestContext.Current.CancellationToken);

        var now = DateTimeOffset.UtcNow;
        var archiveChapter = new Chapter(
            Guid.NewGuid(), Guid.NewGuid(), SourceType.Local, "sample.cbz", "Sample",
            null, null, 1, "Sample", ChapterStorageType.Archive, archivePath,
            2, 0, now, null, null, null, null, now, now);

        var dirChapter = new Chapter(
            Guid.NewGuid(), Guid.NewGuid(), SourceType.Local, "folder_chapter", "Folder",
            null, null, 2, "Folder", ChapterStorageType.Directory, chapterDir,
            2, 0, now, null, null, null, null, now, now);

        var source = new LocalMangaSource();

        var archiveProvider = source.CreatePageProvider(archiveChapter);
        var archivePages = await archiveProvider.GetPagesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["2.jpg", "10.jpg"], archivePages.Select(static p => p.Name).ToArray());

        await using (var stream = await archiveProvider.OpenPageStreamAsync(archivePages[0], TestContext.Current.CancellationToken))
        using (var sr = new StreamReader(stream))
        {
            Assert.Equal("two", await sr.ReadToEndAsync(TestContext.Current.CancellationToken));
        }

        var dirProvider = source.CreatePageProvider(dirChapter);
        var dirPages = await dirProvider.GetPagesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["2.png", "10.png"], dirPages.Select(static p => p.Name).ToArray());

        await using (var stream = await dirProvider.OpenPageStreamAsync(dirPages[1], TestContext.Current.CancellationToken))
        using (var sr = new StreamReader(stream))
        {
            Assert.Equal("ten", await sr.ReadToEndAsync(TestContext.Current.CancellationToken));
        }
    }

    private static void AddTextEntry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName);
        using var stream = entry.Open();
        stream.Write(Encoding.UTF8.GetBytes(content));
    }
}
