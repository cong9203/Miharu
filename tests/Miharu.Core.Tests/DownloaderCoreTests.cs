using Miharu.Core.Downloads;

namespace Miharu.Core.Tests;

public sealed class DownloaderCoreTests
{
    [Theory]
    [InlineData("https://www.pixiv.net/artworks/12345678", DownloadSourceKind.Pixiv, "https://www.pixiv.net/artworks/12345678", "12345678", "Pixiv")]
    [InlineData("https://www.pixiv.net/en/artworks/98765432", DownloadSourceKind.Pixiv, "https://www.pixiv.net/artworks/98765432", "98765432", "Pixiv")]
    [InlineData("https://www.pixiv.net/member_illust.php?mode=medium&illust_id=55443322", DownloadSourceKind.Pixiv, "https://www.pixiv.net/artworks/55443322", "55443322", "Pixiv")]
    [InlineData("https://hitomi.la/galleries/2468135.html", DownloadSourceKind.Hitomi, "https://hitomi.la/galleries/2468135.html", "2468135", "Hitomi.la")]
    [InlineData("https://hitomi.la/doujinshi/sample-title-english-1357924.html", DownloadSourceKind.Hitomi, "https://hitomi.la/doujinshi/sample-title-english-1357924.html", "1357924", "Hitomi.la")]
    [InlineData("https://hitomi.la/reader/998877.html", DownloadSourceKind.Hitomi, "https://hitomi.la/reader/998877.html", "998877", "Hitomi.la")]
    [InlineData("https://mangadex.org/title/a96676e5-8ae2-425e-b549-7f15dd34a6d8/kaguya-sama", DownloadSourceKind.MangaDex, "https://mangadex.org/title/a96676e5-8ae2-425e-b549-7f15dd34a6d8/kaguya-sama", "a96676e5-8ae2-425e-b549-7f15dd34a6d8", "MangaDex")]
    [InlineData("https://danbooru.donmai.us/posts/7654321", DownloadSourceKind.GalleryDl, "https://danbooru.donmai.us/posts/7654321", "7654321", "danbooru.donmai.us")]
    public void DownloadUrlClassifier_ClassifiesSupportedSourcesAccurately(
        string input,
        DownloadSourceKind expectedKind,
        string expectedCanonical,
        string expectedId,
        string expectedSite)
    {
        bool ok = DownloadUrlClassifier.TryClassify(input, out ClassifiedDownloadUrl? result);
        Assert.True(ok);
        Assert.NotNull(result);
        Assert.Equal(expectedKind, result.SourceKind);
        Assert.Equal(expectedCanonical, result.CanonicalUrl);
        Assert.Equal(expectedId, result.ExternalItemId);
        Assert.Equal(expectedSite, result.SiteName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a url")]
    [InlineData("ftp://example.com/file.zip")]
    [InlineData("javascript:alert(1)")]
    public void DownloadUrlClassifier_RejectsInvalidOrNonHttpUrls(string input)
    {
        Assert.False(DownloadUrlClassifier.TryClassify(input, out ClassifiedDownloadUrl? result));
        Assert.Null(result);
    }

    [Fact]
    public void DownloadUrlClassifier_ExtractCandidateUrls_HandlesMultiLinePasteAndDeduplicates()
    {
        string paste = """
            https://www.pixiv.net/artworks/111
            # comment line ignored
            https://hitomi.la/galleries/222.html
            https://www.pixiv.net/artworks/111
              "https://danbooru.donmai.us/posts/333"
            """;

        IReadOnlyList<string> extracted = DownloadUrlClassifier.ExtractCandidateUrls(paste);
        Assert.Equal(3, extracted.Count);
        Assert.Equal("https://www.pixiv.net/artworks/111", extracted[0]);
        Assert.Equal("https://hitomi.la/galleries/222.html", extracted[1]);
        Assert.Equal("https://danbooru.donmai.us/posts/333", extracted[2]);
    }

    [Fact]
    public void DownloadPathTemplateResolver_ResolvesTokensSanitizesWindowsCharsAndBlocksTraversal()
    {
        string baseDir = Path.Combine(Path.GetTempPath(), "miharu-resolver-test");
        var context = new DownloadTemplateContext(
            Title: "My: Invalid*Title? <Vol.1>",
            Artist: "CON",
            Id: "12345",
            Chapter: "../../Ch. 01",
            Site: "Pixiv");

        string resolved = DownloadPathTemplateResolver.ResolveOutputPath(
            baseDir,
            "../../{Artist}/{Id} - {Title}/{Chapter}",
            context);

        string normalizedBase = Path.GetFullPath(baseDir);
        Assert.StartsWith(normalizedBase + Path.DirectorySeparatorChar, resolved, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("..", resolved, StringComparison.Ordinal);

        string relative = Path.GetRelativePath(normalizedBase, resolved);
        string[] segments = relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, segments.Length);
        Assert.Equal("_CON", segments[0]);
        Assert.StartsWith("12345 - My Invalid Title Vol.1", segments[1], StringComparison.Ordinal);
        Assert.DoesNotContain(":", segments[1], StringComparison.Ordinal);
        Assert.DoesNotContain("*", segments[1], StringComparison.Ordinal);
        Assert.DoesNotContain("?", segments[1], StringComparison.Ordinal);
    }

    [Fact]
    public void DownloadPathTemplateResolver_ClampsOverlongSegments()
    {
        string baseDir = Path.Combine(Path.GetTempPath(), "miharu-clamp-test");
        string longTitle = new('A', 220);

        string resolved = DownloadPathTemplateResolver.ResolveOutputPath(
            baseDir,
            "{Title}",
            new DownloadTemplateContext(longTitle, null, null, null, "Hitomi.la"));

        string folderName = Path.GetFileName(resolved);
        Assert.True(folderName.Length <= DownloadPathTemplateResolver.DefaultMaxSegmentLength);
    }

    [Fact]
    public void DownloadPathTemplateResolver_FormatsPageFileNamesDeterministically()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        Assert.Equal("001.jpg", DownloadPathTemplateResolver.FormatPageFileName(1, 25, "img_p0.jpg", DownloadFileNamingFormat.Number, used));
        Assert.Equal("002.png", DownloadPathTemplateResolver.FormatPageFileName(2, 25, "img_p1.png", DownloadFileNamingFormat.Number, used));

        // 4-digit padding when total pages >= 1000
        Assert.Equal("0007.webp", DownloadPathTemplateResolver.FormatPageFileName(7, 1200, "p7.webp", DownloadFileNamingFormat.Number));

        // Number + Original
        Assert.Equal("003 - cover art.jpg", DownloadPathTemplateResolver.FormatPageFileName(3, 50, "cover:art?.jpg", DownloadFileNamingFormat.NumberPlusOriginal));

        // Original with duplicate collision disambiguation
        var originalUsed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Assert.Equal("page.png", DownloadPathTemplateResolver.FormatPageFileName(1, 2, "page.png", DownloadFileNamingFormat.Original, originalUsed));
        Assert.Equal("page (2).png", DownloadPathTemplateResolver.FormatPageFileName(2, 2, "page.png", DownloadFileNamingFormat.Original, originalUsed));
    }

    [Fact]
    public void DownloadTelemetryFormatter_IncludesSpeedOnlyWhenDownloading()
    {
        string active = DownloadTelemetryFormatter.FormatTelemetryLine(
            DownloadJobStatus.Downloading,
            completedPages: 14,
            totalPages: 32,
            downloadedBytes: 18_400_000,
            bytesPerSecond: 4_200_000);

        Assert.Contains("14 / 32 (44%)", active, StringComparison.Ordinal);
        Assert.Contains("MB/s", active, StringComparison.Ordinal);

        foreach (DownloadJobStatus nonActive in new[]
        {
            DownloadJobStatus.Completed,
            DownloadJobStatus.Paused,
            DownloadJobStatus.Queued,
            DownloadJobStatus.Failed,
            DownloadJobStatus.Packaging
        })
        {
            string line = DownloadTelemetryFormatter.FormatTelemetryLine(
                nonActive,
                completedPages: 14,
                totalPages: 32,
                downloadedBytes: 18_400_000,
                bytesPerSecond: 4_200_000);

            Assert.DoesNotContain("/s", line, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void DownloadPathTemplateResolver_IsPathInsideAnyLibraryRoot_EnforcesDirectoryBoundary()
    {
        string rootBase = Path.Combine(Path.GetTempPath(), "miharu-lib-root-test");
        string libraryRoot = Path.Combine(rootBase, "Manga");
        string nestedArchive = Path.Combine(libraryRoot, "Artist", "Title.cbz");
        string siblingPrefixPath = Path.Combine(rootBase, "Manga2", "Title.cbz");

        Assert.True(DownloadPathTemplateResolver.IsPathInsideAnyLibraryRoot(nestedArchive, [libraryRoot]));
        Assert.True(DownloadPathTemplateResolver.IsPathInsideAnyLibraryRoot(libraryRoot, [libraryRoot]));
        Assert.False(DownloadPathTemplateResolver.IsPathInsideAnyLibraryRoot(siblingPrefixPath, [libraryRoot]));
        Assert.False(DownloadPathTemplateResolver.IsPathInsideAnyLibraryRoot(null, [libraryRoot]));
    }
}
