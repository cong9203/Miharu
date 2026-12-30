using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;

namespace Miharu.Core.Tests;

public sealed class MangaDexCoreTests
{
    private const string SampleMangaId = "32d76d19-8a05-4db0-9fc2-e0b0648fe9d0";
    private const string SampleChapterId = "4b7f2b9d-6a8f-4e15-9a21-6c8f3f72a811";

    [Fact]
    public void MangaDexUrlParser_ParsesChapterAndTitleUrlsAndRejectsInvalid()
    {
        Assert.True(MangaDexUrlParser.TryParse($"https://mangadex.org/chapter/{SampleChapterId}/3", out MangaDexUrlTarget? ch));
        Assert.NotNull(ch);
        Assert.Equal(MangaDexUrlKind.Chapter, ch.Kind);
        Assert.Equal(SampleChapterId, ch.Id);
        Assert.Equal($"https://mangadex.org/chapter/{SampleChapterId}", ch.CanonicalUrl);

        Assert.True(MangaDexUrlParser.TryParse($"https://mangadex.org/title/{SampleMangaId}/solo-leveling", out MangaDexUrlTarget? title));
        Assert.NotNull(title);
        Assert.Equal(MangaDexUrlKind.Manga, title.Kind);
        Assert.Equal(SampleMangaId, title.Id);
        Assert.Equal($"https://mangadex.org/title/{SampleMangaId}", title.CanonicalUrl);

        Assert.False(MangaDexUrlParser.TryParse("https://mangadex.org/title/not-a-guid", out _));
        Assert.False(MangaDexUrlParser.TryParse("https://example.com/chapter/" + SampleChapterId, out _));
    }

    [Fact]
    public void DownloadUrlClassifier_ClassifiesMangaDexCanonicalUrls()
    {
        Assert.True(DownloadUrlClassifier.TryClassify($"https://mangadex.org/chapter/{SampleChapterId}", out ClassifiedDownloadUrl? classified));
        Assert.NotNull(classified);
        Assert.Equal(DownloadSourceKind.MangaDex, classified.SourceKind);
        Assert.Equal(SampleChapterId, classified.ExternalItemId);
        Assert.Equal($"https://mangadex.org/chapter/{SampleChapterId}", classified.CanonicalUrl);
    }

    [Fact]
    public void MangaDexAtHomeServer_ResolvesDataAndDataSaverUrlsWithFallback()
    {
        var server = new MangaDexAtHomeServer(
            BaseUrl: "https://uploads.mangadex.org/",
            ChapterHash: "abc123hash",
            DataFiles: ["1-full.png", "2-full.png"],
            DataSaverFiles: ["1-saver.jpg", "2-saver.jpg"]);

        IReadOnlyList<string> originalUrls = server.ResolvePageUrls(MangaDexReadingQuality.Original);
        Assert.Equal(2, originalUrls.Count);
        Assert.Equal("https://uploads.mangadex.org/data/abc123hash/1-full.png", originalUrls[0]);

        IReadOnlyList<string> saverUrls = server.ResolvePageUrls(MangaDexReadingQuality.DataSaver);
        Assert.Equal(2, saverUrls.Count);
        Assert.Equal("https://uploads.mangadex.org/data-saver/abc123hash/1-saver.jpg", saverUrls[0]);

        // Fallback to data when dataSaver is empty
        var noSaverServer = new MangaDexAtHomeServer(
            BaseUrl: "https://uploads.mangadex.org",
            ChapterHash: "abc123hash",
            DataFiles: ["1-full.png"],
            DataSaverFiles: []);

        IReadOnlyList<string> fallbackUrls = noSaverServer.ResolvePageUrls(MangaDexReadingQuality.DataSaver);
        Assert.Single(fallbackUrls);
        Assert.Equal("https://uploads.mangadex.org/data/abc123hash/1-full.png", fallbackUrls[0]);
    }

    [Fact]
    public void MangaDexChapter_IdentifiesExternalOnlyAndFormatsLabels()
    {
        var externalChapter = new MangaDexChapter(
            Id: SampleChapterId,
            MangaId: SampleMangaId,
            Volume: "2",
            ChapterNumber: "14",
            Title: "Official Release",
            TranslatedLanguage: "en",
            ScanlationGroup: "MangaPlus",
            PageCount: 0,
            ExternalUrl: "https://mangaplus.shueisha.co.jp/viewer/123",
            PublishAtUtc: DateTimeOffset.UtcNow);

        Assert.True(externalChapter.IsExternalOnly);
        Assert.Equal("Vol. 2 Ch. 14", externalChapter.ShortChapterLabel);
        Assert.Equal("Vol. 2 Ch. 14 — Official Release", externalChapter.DisplayTitle);

        var readableOneshot = new MangaDexChapter(
            Id: SampleChapterId,
            MangaId: SampleMangaId,
            Volume: null,
            ChapterNumber: null,
            Title: null,
            TranslatedLanguage: "vi",
            ScanlationGroup: null,
            PageCount: 24,
            ExternalUrl: null,
            PublishAtUtc: DateTimeOffset.UtcNow);

        Assert.False(readableOneshot.IsExternalOnly);
        Assert.Equal("Oneshot", readableOneshot.ShortChapterLabel);
        Assert.Equal("Oneshot", readableOneshot.DisplayTitle);
    }

    [Fact]
    public void MangaDexLanguageAndRatingSanitization_NormalizesCleanly()
    {
        string[] langs = MangaDexLanguage.SanitizeCodes(["EN", "zh-hk", "invalid", "vi", "en"], allowEmptyForAll: true);
        Assert.Equal(["en", "zh", "vi"], langs);

        string[] emptyAllowed = MangaDexLanguage.SanitizeCodes([], allowEmptyForAll: true);
        Assert.Empty(emptyAllowed);

        string[] ratingsFallback = MangaDexContentRating.SanitizeRatings(["bogus"]);
        Assert.Equal(["safe", "suggestive"], ratingsFallback);
    }
}
