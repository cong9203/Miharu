using Miharu.Core.Models;
using Miharu.Infrastructure.IO;
using Miharu.Infrastructure.Persistence;

namespace Miharu.Infrastructure.Tests;

public sealed class InfrastructureSharedHelpersTests : IDisposable
{
    private readonly string _tempDir;

    public InfrastructureSharedHelpersTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"miharu-helpers-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        FileSystemCleanup.TryDeleteDirectory(_tempDir);
    }

    [Fact]
    public void FileSystemCleanup_HandlesMissingNullFileAndRecursiveDirectory()
    {
        Assert.False(FileSystemCleanup.TryDeleteFile(null));
        Assert.False(FileSystemCleanup.TryDeleteFile("   "));
        Assert.False(FileSystemCleanup.TryDeleteFile(Path.Combine(_tempDir, "missing.tmp")));
        Assert.False(FileSystemCleanup.TryDeleteDirectory(null));
        Assert.False(FileSystemCleanup.TryDeleteDirectory(Path.Combine(_tempDir, "missing-dir")));
        Assert.False(FileSystemCleanup.TryDeleteFileOrDirectory(null));
        Assert.False(FileSystemCleanup.TryDeleteFileOrDirectory(Path.Combine(_tempDir, "nope")));

        string filePath = Path.Combine(_tempDir, "sample.tmp");
        File.WriteAllText(filePath, "hello");
        Assert.True(FileSystemCleanup.TryDeleteFile(filePath));
        Assert.False(File.Exists(filePath));

        string nestedDir = Path.Combine(_tempDir, "nested", "inner");
        Directory.CreateDirectory(nestedDir);
        File.WriteAllText(Path.Combine(nestedDir, "leaf.txt"), "data");
        string rootDir = Path.Combine(_tempDir, "nested");
        Assert.True(FileSystemCleanup.TryDeleteDirectory(rootDir));
        Assert.False(Directory.Exists(rootDir));

        string fileTarget = Path.Combine(_tempDir, "combo.bin");
        File.WriteAllText(fileTarget, "bytes");
        Assert.True(FileSystemCleanup.TryDeleteFileOrDirectory(fileTarget));
        Assert.False(File.Exists(fileTarget));

        string dirTarget = Path.Combine(_tempDir, "combo-dir");
        Directory.CreateDirectory(dirTarget);
        File.WriteAllText(Path.Combine(dirTarget, "item.bin"), "bytes");
        Assert.True(FileSystemCleanup.TryDeleteFileOrDirectory(dirTarget));
        Assert.False(Directory.Exists(dirTarget));
    }

    [Fact]
    public void SqliteValueConverter_RoundTripsGuidsAndUtcTimestampsWithFallbacks()
    {
        var id = Guid.NewGuid();
        string formattedId = SqliteValueConverter.FormatGuid(id);
        Assert.Equal(id, SqliteValueConverter.ParseGuid(formattedId));
        Assert.Equal(id, SqliteValueConverter.ParseGuidOrFallback(formattedId, Guid.Empty));

        var fallbackGuid = Guid.NewGuid();
        Assert.Equal(fallbackGuid, SqliteValueConverter.ParseGuidOrFallback("not-a-guid", fallbackGuid));
        Assert.Equal(fallbackGuid, SqliteValueConverter.ParseGuidOrFallback(null, fallbackGuid));

        var nonUtc = new DateTimeOffset(2027, 1, 15, 14, 30, 0, TimeSpan.FromHours(7));
        string formattedTs = SqliteValueConverter.FormatTimestamp(nonUtc);
        Assert.EndsWith("+00:00", formattedTs, StringComparison.Ordinal);
        Assert.Equal(nonUtc.ToUniversalTime(), SqliteValueConverter.ParseTimestamp(formattedTs));

        Assert.Null(SqliteValueConverter.FormatNullableTimestamp(null));
        Assert.Equal(formattedTs, SqliteValueConverter.FormatNullableTimestamp(nonUtc));
        Assert.Null(SqliteValueConverter.ParseNullableTimestamp(null));
        Assert.Null(SqliteValueConverter.ParseNullableTimestamp(string.Empty));
        Assert.Equal(nonUtc.ToUniversalTime(), SqliteValueConverter.ParseNullableTimestamp(formattedTs));

        var fallbackTs = new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(fallbackTs, SqliteValueConverter.ParseTimestampOrDefault("bad-date", fallbackTs));
        Assert.Equal(nonUtc.ToUniversalTime(), SqliteValueConverter.ParseTimestampOrDefault(formattedTs, fallbackTs));

        Assert.Null(SqliteValueConverter.TryParseNullableTimestamp(null));
        Assert.Null(SqliteValueConverter.TryParseNullableTimestamp("bad-date"));
        Assert.Equal(nonUtc.ToUniversalTime(), SqliteValueConverter.TryParseNullableTimestamp(formattedTs));
    }

    [Fact]
    public void SupportedMediaFormats_PreservesReaderAndDownloaderSetsAndNormalizesExtensions()
    {
        // Reader set accepts core static formats only.
        Assert.True(SupportedMediaFormats.IsSupportedReaderImageFile("page.JPG"));
        Assert.True(SupportedMediaFormats.IsSupportedReaderImageFile("page.jpeg"));
        Assert.True(SupportedMediaFormats.IsSupportedReaderImageFile("page.png"));
        Assert.True(SupportedMediaFormats.IsSupportedReaderImageFile("page.webp"));
        Assert.False(SupportedMediaFormats.IsSupportedReaderImageFile("anim.gif"));
        Assert.False(SupportedMediaFormats.IsSupportedReaderImageFile("photo.avif"));
        Assert.False(SupportedMediaFormats.IsSupportedReaderImageFile("photo.jxl"));
        Assert.False(SupportedMediaFormats.IsSupportedReaderImageFile(null));
        Assert.False(SupportedMediaFormats.IsSupportedReaderImageFile("noext"));

        // Downloader set accepts extended formats including animated/modern codecs.
        Assert.True(SupportedMediaFormats.IsSupportedDownloadImageFile("anim.gif"));
        Assert.True(SupportedMediaFormats.IsSupportedDownloadImageFile("scan.bmp"));
        Assert.True(SupportedMediaFormats.IsSupportedDownloadImageFile("photo.AVIF"));
        Assert.True(SupportedMediaFormats.IsSupportedDownloadImageFile("photo.jxl"));
        Assert.False(SupportedMediaFormats.IsSupportedDownloadImageFile("video.mp4"));
        Assert.False(SupportedMediaFormats.IsSupportedDownloadImageFile("   "));

        Assert.Equal(".png", SupportedMediaFormats.NormalizeDownloadImageExtension(" PNG "));
        Assert.Equal(".jxl", SupportedMediaFormats.NormalizeDownloadImageExtension("jxl"));
        Assert.Equal(".avif", SupportedMediaFormats.NormalizeDownloadImageExtension(".AVIF"));
        Assert.Equal(".jpg", SupportedMediaFormats.NormalizeDownloadImageExtension(".exe"));
        Assert.Equal(".webp", SupportedMediaFormats.NormalizeDownloadImageExtension(null, ".webp"));

        Assert.True(SupportedMediaFormats.IsSupportedArchiveFile("vol.cbz"));
        Assert.True(SupportedMediaFormats.IsSupportedArchiveFile("vol.CB7"));
        Assert.False(SupportedMediaFormats.IsSupportedArchiveFile("book.pdf"));
        Assert.True(SupportedMediaFormats.IsSupportedPdfFile("book.PDF"));
        Assert.True(SupportedMediaFormats.IsSupportedChapterFile("book.pdf"));
        Assert.True(SupportedMediaFormats.IsSupportedChapterFile("vol.cbr"));
        Assert.False(SupportedMediaFormats.IsSupportedChapterFile("notes.txt"));
    }
}
