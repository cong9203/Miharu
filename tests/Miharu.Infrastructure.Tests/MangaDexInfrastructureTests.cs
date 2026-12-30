using System.IO.Compression;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;
using Miharu.Infrastructure.Downloads;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.MangaDex;

namespace Miharu.Infrastructure.Tests;

public sealed class MangaDexInfrastructureTests : IDisposable
{
    private readonly string _tempRoot;

    public MangaDexInfrastructureTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"miharu_md_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup race.
        }
    }

    [Fact]
    public void MangaDexJsonParser_ParsesMangaListWithCoverAndLocalizedTitleFallback()
    {
        const string json = """
        {
          "result": "ok",
          "total": 2,
          "offset": 0,
          "limit": 24,
          "data": [
            {
              "id": "32d76d19-8a05-4db0-9fc2-e0b0648fe9d0",
              "type": "manga",
              "attributes": {
                "title": { "ja-ro": "Sousou no Frieren" },
                "altTitles": [ { "en": "Frieren: Beyond Journey's End" } ],
                "description": { "en": "An elf mage's journey." },
                "status": "ongoing",
                "contentRating": "safe",
                "year": 2020,
                "tags": [
                  { "id": "t1", "attributes": { "name": { "en": "Adventure" }, "group": "genre" } },
                  { "id": "t2", "attributes": { "name": { "en": "Fantasy" }, "group": "genre" } }
                ]
              },
              "relationships": [
                { "id": "a1", "type": "author", "attributes": { "name": "Kanehito Yamada" } },
                { "id": "a2", "type": "artist", "attributes": { "name": "Tsukasa Abe" } },
                { "id": "c1", "type": "cover_art", "attributes": { "fileName": "cover-abc.jpg" } }
              ]
            },
            {
              "id": "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
              "type": "manga",
              "attributes": {
                "title": { "ja-ro": "Fallback Romaji Title" },
                "altTitles": [],
                "description": {},
                "status": "completed",
                "contentRating": "suggestive",
                "year": 2019,
                "tags": []
              },
              "relationships": []
            }
          ]
        }
        """;

        MangaDexPagedResult<MangaDexManga> result = MangaDexJsonParser.ParseMangaList(json);
        Assert.Equal(2, result.Total);
        Assert.Equal(2, result.Items.Count);
        Assert.False(result.HasMore);

        MangaDexManga first = result.Items[0];
        Assert.Equal("Frieren: Beyond Journey's End", first.Title);
        Assert.Equal("Kanehito Yamada", first.Author);
        Assert.Equal("Tsukasa Abe", first.Artist);
        Assert.Equal("https://uploads.mangadex.org/covers/32d76d19-8a05-4db0-9fc2-e0b0648fe9d0/cover-abc.jpg.256.jpg", first.CoverThumbnailUrl);
        Assert.Equal("https://uploads.mangadex.org/covers/32d76d19-8a05-4db0-9fc2-e0b0648fe9d0/cover-abc.jpg.512.jpg", first.CoverDetailUrl);
        Assert.Equal(2, first.Tags.Count);

        MangaDexManga second = result.Items[1];
        Assert.Equal("Fallback Romaji Title", second.Title);
        Assert.Null(second.CoverThumbnailUrl);
    }

    [Fact]
    public void MangaDexJsonParser_ParsesChapterFeedWithScanlationGroupAndExternalDetection()
    {
        const string json = """
        {
          "result": "ok",
          "total": 2,
          "offset": 0,
          "limit": 100,
          "data": [
            {
              "id": "11111111-1111-1111-1111-111111111111",
              "type": "chapter",
              "attributes": {
                "volume": "1",
                "chapter": "1",
                "title": "The Journey's End",
                "translatedLanguage": "en",
                "pages": 28,
                "externalUrl": null,
                "publishAt": "2024-01-15T12:00:00+00:00"
              },
              "relationships": [
                { "id": "g1", "type": "scanlation_group", "attributes": { "name": "Kirei Cake" } }
              ]
            },
            {
              "id": "22222222-2222-2222-2222-222222222222",
              "type": "chapter",
              "attributes": {
                "volume": "1",
                "chapter": "2",
                "title": "Official Link",
                "translatedLanguage": "en",
                "pages": 0,
                "externalUrl": "https://mangaplus.shueisha.co.jp/viewer/999",
                "publishAt": "2024-01-22T12:00:00+00:00"
              },
              "relationships": []
            }
          ]
        }
        """;

        MangaDexPagedResult<MangaDexChapter> feed = MangaDexJsonParser.ParseChapterFeed(json, "manga-1");
        Assert.Equal(2, feed.Items.Count);

        MangaDexChapter readable = feed.Items[0];
        Assert.False(readable.IsExternalOnly);
        Assert.Equal("Kirei Cake", readable.ScanlationGroup);
        Assert.Equal(28, readable.PageCount);

        MangaDexChapter external = feed.Items[1];
        Assert.True(external.IsExternalOnly);
        Assert.Equal("https://mangaplus.shueisha.co.jp/viewer/999", external.ExternalUrl);
    }

    [Fact]
    public void MangaDexJsonParser_ParsesAtHomeServerForDataAndDataSaver()
    {
        const string json = """
        {
          "result": "ok",
          "baseUrl": "https://cmdxd98sb0x3yprd.mangadex.network",
          "chapter": {
            "hash": "9f8e7d6c",
            "data": ["x1.png", "x2.png"],
            "dataSaver": ["s1.jpg", "s2.jpg"]
          }
        }
        """;

        MangaDexAtHomeServer atHome = MangaDexJsonParser.ParseAtHomeServer(json);
        Assert.Equal("https://cmdxd98sb0x3yprd.mangadex.network", atHome.BaseUrl);
        Assert.Equal("9f8e7d6c", atHome.ChapterHash);
        Assert.Equal(["https://cmdxd98sb0x3yprd.mangadex.network/data/9f8e7d6c/x1.png", "https://cmdxd98sb0x3yprd.mangadex.network/data/9f8e7d6c/x2.png"],
            atHome.ResolvePageUrls(MangaDexReadingQuality.Original));
        Assert.Equal(["https://cmdxd98sb0x3yprd.mangadex.network/data-saver/9f8e7d6c/s1.jpg", "https://cmdxd98sb0x3yprd.mangadex.network/data-saver/9f8e7d6c/s2.jpg"],
            atHome.ResolvePageUrls(MangaDexReadingQuality.DataSaver));
    }

    [Fact]
    public async Task MangaDexDownloadHandler_StreamsStagesAndPostProcessesToCbzWithResume()
    {
        string chapterId = "4b7f2b9d-6a8f-4e15-9a21-6c8f3f72a811";
        string mangaId = "32d76d19-8a05-4db0-9fc2-e0b0648fe9d0";

        var fakeApi = new FakeMangaDexApiClient(mangaId, chapterId);
        var fakeImages = new FakeMangaDexImageClient();
        string thumbRoot = Path.Combine(_tempRoot, "thumbs");
        var thumbHelper = new DownloadThumbnailHelper(thumbRoot, new SkiaPageDecoder());

        var handler = new MangaDexDownloadHandler(
            fakeApi,
            fakeImages,
            thumbHelper,
            () => MangaDexReadingQuality.Original);

        string stagingDir = Path.Combine(_tempRoot, "staging", "job1");
        Directory.CreateDirectory(stagingDir);

        // Pre-seed page 1 to verify resume skipping
        string preSeededPage1 = Path.Combine(stagingDir, "page_00001_p1.jpg");
        await File.WriteAllBytesAsync(preSeededPage1, [0xFF, 0xD8, 0xFF, 0xD9], TestContext.Current.CancellationToken);

        var job = new DownloadJob(
            Id: Guid.NewGuid(),
            SourceKind: DownloadSourceKind.MangaDex,
            SourceUrl: $"https://mangadex.org/chapter/{chapterId}",
            Title: "Initial",
            Artist: null,
            Tags: [],
            ThumbnailPath: null,
            WorkingDirectory: stagingDir,
            OutputPath: null,
            Status: DownloadJobStatus.Downloading,
            TotalPages: 0,
            CompletedPages: 0,
            DownloadedBytes: 0,
            ErrorMessage: null,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            UpdatedAtUtc: DateTimeOffset.UtcNow,
            CompletedAtUtc: null,
            ExternalItemId: chapterId,
            ChapterLabel: "Ch. 12",
            SiteName: "MangaDex");

        DownloadMetadataUpdate? resolvedMeta = null;
        int progressCalls = 0;

        DownloadSourceExecutionResult execResult = await handler.DownloadToStagingAsync(
            job,
            stagingDir,
            new DownloadExecutionCallbacks(
                OnMetadataResolved: m => resolvedMeta = m,
                OnThumbnailAvailable: _ => { },
                OnProgress: _ => progressCalls++),
            TestContext.Current.CancellationToken);

        Assert.NotNull(resolvedMeta);
        Assert.Equal("Frieren — Ch. 12", resolvedMeta.Title);
        Assert.Equal(2, execResult.StagedFiles.Count);
        Assert.Equal(1, fakeImages.DownloadCount); // Page 1 skipped on resume, only Page 2 downloaded!
        Assert.True(progressCalls >= 2);

        // Verify post-processing into {Title}/{Chapter}.cbz with ComicInfo.xml
        string outDir = Path.Combine(_tempRoot, "output");
        var postProcessor = new DownloadPostProcessor();
        string outputPath = await postProcessor.ProcessAsync(
            job,
            execResult,
            new DownloadPostProcessOptions(
                BaseDownloadDirectory: outDir,
                FileNamingFormat: DownloadFileNamingFormat.Number,
                GenerateComicInfoXml: true,
                OutputFormat: DownloadOutputFormat.Cbz,
                SubfolderPattern: DownloadPathTemplateResolver.DefaultMangaDexPattern),
            TestContext.Current.CancellationToken);

        Assert.EndsWith(".cbz", outputPath, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(outputPath));
        Assert.Contains("Frieren", outputPath, StringComparison.Ordinal);
        Assert.Contains("Ch. 12", outputPath, StringComparison.Ordinal);

        using ZipArchive zip = ZipFile.OpenRead(outputPath);
        Assert.Contains(zip.Entries, e => e.Name == "001.jpg");
        Assert.Contains(zip.Entries, e => e.Name == "002.jpg");
        Assert.Contains(zip.Entries, e => e.Name == "ComicInfo.xml");
    }

    private sealed class FakeMangaDexApiClient(string mangaId, string chapterId) : IMangaDexApiClient
    {
        public Task<MangaDexPagedResult<MangaDexManga>> GetLatestMangaAsync(IReadOnlyList<string> languages, IReadOnlyList<string> contentRatings, int limit = 24, int offset = 0, CancellationToken cancellationToken = default)
            => Task.FromResult(new MangaDexPagedResult<MangaDexManga>([], 0, offset, limit));

        public Task<MangaDexPagedResult<MangaDexManga>> GetPopularMangaAsync(IReadOnlyList<string> languages, IReadOnlyList<string> contentRatings, int limit = 24, int offset = 0, CancellationToken cancellationToken = default)
            => Task.FromResult(new MangaDexPagedResult<MangaDexManga>([], 0, offset, limit));

        public Task<MangaDexPagedResult<MangaDexManga>> SearchMangaAsync(string query, string? statusFilter, IReadOnlyList<string> languages, IReadOnlyList<string> contentRatings, int limit = 24, int offset = 0, CancellationToken cancellationToken = default)
            => Task.FromResult(new MangaDexPagedResult<MangaDexManga>([], 0, offset, limit));

        public Task<MangaDexManga> GetMangaDetailAsync(string id, CancellationToken cancellationToken = default)
            => Task.FromResult(new MangaDexManga(mangaId, "Frieren", "Synopsis", "Kanehito Yamada", "Tsukasa Abe", "ongoing", "safe", 2020, "c.jpg", [new MangaDexTag("1", "Fantasy")]));

        public Task<MangaDexPagedResult<MangaDexChapter>> GetMangaChaptersAsync(string id, IReadOnlyList<string> languages, IReadOnlyList<string> contentRatings, bool ascending = false, int limit = 100, int offset = 0, CancellationToken cancellationToken = default)
            => Task.FromResult(new MangaDexPagedResult<MangaDexChapter>([], 0, offset, limit));

        public Task<IReadOnlyList<MangaDexChapter>> GetAllReadableChaptersAsync(string id, IReadOnlyList<string> languages, IReadOnlyList<string> contentRatings, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<MangaDexChapter>>([]);

        public async Task<MangaDexChapterMetadataResult> GetChapterWithMangaAsync(string id, CancellationToken cancellationToken = default)
        {
            MangaDexManga manga = await GetMangaDetailAsync(mangaId, cancellationToken);
            var chapter = new MangaDexChapter(chapterId, mangaId, "2", "12", "Test", "en", "GroupA", 2, null, DateTimeOffset.UtcNow);
            return new MangaDexChapterMetadataResult(chapter, manga);
        }

        public Task<MangaDexAtHomeServer> GetAtHomeServerAsync(string id, CancellationToken cancellationToken = default)
            => Task.FromResult(new MangaDexAtHomeServer("https://uploads.mangadex.org", "hash1", ["p1.jpg", "p2.jpg"], ["s1.jpg", "s2.jpg"]));
    }

    private sealed class FakeMangaDexImageClient : IMangaDexImageClient
    {
        public int DownloadCount { get; private set; }

        public Task<Stream> OpenImageStreamAsync(string imageUrl, CancellationToken cancellationToken = default)
            => Task.FromResult<Stream>(new MemoryStream([0xFF, 0xD8, 0xFF, 0xD9]));

        public async Task<long> DownloadImageToFileAsync(string imageUrl, string destinationPath, Action<long>? onBytesReceived = null, CancellationToken cancellationToken = default)
        {
            DownloadCount++;
            byte[] payload = [0xFF, 0xD8, 0xFF, 0xD9, 0x00, 0x01];
            await File.WriteAllBytesAsync(destinationPath, payload, cancellationToken);
            onBytesReceived?.Invoke(payload.Length);
            return payload.Length;
        }
    }
}
