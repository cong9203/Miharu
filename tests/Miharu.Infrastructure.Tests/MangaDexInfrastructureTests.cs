using System.IO.Compression;
using Microsoft.Data.Sqlite;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;
using Miharu.Core.Models;
using Miharu.Infrastructure.Downloads;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.MangaDex;
using Miharu.Infrastructure.Persistence;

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

        public Task<IReadOnlyList<MangaDexTag>> GetTagsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<MangaDexTag>>([]);

        public Task<MangaDexPagedResult<MangaDexManga>> BrowseMangaAsync(MangaDexBrowseQuery query, int limit = 24, int offset = 0, CancellationToken cancellationToken = default)
            => Task.FromResult(new MangaDexPagedResult<MangaDexManga>([], 0, offset, limit));

        public Task<IReadOnlyList<MangaDexManga>> GetMangaByIdsAsync(IReadOnlyList<string> mangaIds, IReadOnlyList<string> contentRatings, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<MangaDexManga>>([]);

        public Task<MangaDexMangaStatistics?> GetMangaStatisticsAsync(string id, CancellationToken cancellationToken = default)
            => Task.FromResult<MangaDexMangaStatistics?>(null);

        public Task<IReadOnlyList<MangaDexCoverArt>> GetMangaCoversAsync(string id, int limit = 100, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<MangaDexCoverArt>>([]);

        public Task<MangaDexManga> GetRandomMangaAsync(IReadOnlyList<string> contentRatings, IReadOnlyList<string>? includedTagIds = null, IReadOnlyList<string>? excludedTagIds = null, CancellationToken cancellationToken = default)
            => GetMangaDetailAsync(mangaId, cancellationToken);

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

    [Fact]
    public async Task SqliteMangaDexStorageRepository_MigrationIdempotent_CrudStickyCompletedAndCleanup()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string dbPath = Path.Combine(_tempRoot, "md-storage.db");
        var pathProvider = DefaultDatabasePathProvider.ForPath(dbPath, StorageMode.Portable);
        var factory = new SqliteConnectionFactory(pathProvider, pooling: false);
        var initializer = new SqliteDatabaseInitializer(factory);

        // Apply v008 migration twice to verify idempotency.
        await initializer.InitializeAsync(ct);
        await initializer.InitializeAsync(ct);

        var repo = new SqliteMangaDexStorageRepository(factory);
        var readerSettingsRepo = new SqliteReaderSettingsRepository(factory);

        string mangaId = "32d76d19-8a05-4db0-9fc2-e0b0648fe9d0";
        DateTimeOffset savedAt = DateTimeOffset.UtcNow.AddDays(-1);
        var savedRecord = new MangaDexSavedMangaRecord(
            MangaId: mangaId,
            Title: "Frieren",
            Author: "Kanehito Yamada",
            Artist: "Tsukasa Abe",
            CoverFileName: "cover.jpg",
            CoverUrl: "https://uploads.mangadex.org/covers/x/cover.jpg.256.jpg",
            Status: "ongoing",
            ContentRating: "safe",
            Year: 2020,
            Description: "Initial description",
            SavedAtUtc: savedAt,
            UnreadCount: 3);

        await repo.SaveMangaAsync(savedRecord, ct);
        Assert.True(await repo.IsMangaSavedAsync(mangaId, ct));

        // Re-saving refreshes metadata while preserving SavedAtUtc and UnreadCount.
        await repo.SaveMangaAsync(savedRecord with { Description = "Updated description", UnreadCount = 0, SavedAtUtc = DateTimeOffset.UtcNow }, ct);
        MangaDexSavedMangaRecord? reloaded = await repo.GetSavedMangaByIdAsync(mangaId, ct);
        Assert.NotNull(reloaded);
        Assert.Equal("Updated description", reloaded.Description);
        Assert.Equal(3, reloaded.UnreadCount);
        Assert.False(reloaded.AutoDownloadUpdates);

        // Toggle AutoDownloadUpdates and confirm re-saving metadata preserves the flag.
        await repo.SetMangaAutoDownloadAsync(mangaId, true, ct);
        MangaDexSavedMangaRecord? autoOn = await repo.GetSavedMangaByIdAsync(mangaId, ct);
        Assert.NotNull(autoOn);
        Assert.True(autoOn.AutoDownloadUpdates);

        await repo.SaveMangaAsync(savedRecord with { Description = "Refreshed description", AutoDownloadUpdates = false }, ct);
        MangaDexSavedMangaRecord? preserved = await repo.GetSavedMangaByIdAsync(mangaId, ct);
        Assert.NotNull(preserved);
        Assert.True(preserved.AutoDownloadUpdates);

        // Save per-item ReaderItemSettings and LastReadState for Saved MangaDex title.
        await readerSettingsRepo.UpsertReaderItemSettingsAsync(
            new ReaderItemSettings(
                ReaderItemSourceKind.MangaDexSavedManga,
                mangaId,
                ReadingMode.Webtoon,
                ReadingDirection.LeftToRight,
                ReaderFitPreference.FitWidth,
                OffsetFirstPage: false,
                AutoCropWhiteMargins: true,
                new ReaderColorFilterSettings(IsGrayscale: true, Brightness: 10),
                DateTimeOffset.UtcNow),
            ct);
        await readerSettingsRepo.UpsertLastReadStateAsync(
            new LastReadState(LastReadSourceType.MangaDex, mangaId, "ch-1", 4, DateTimeOffset.UtcNow),
            ct);

        Assert.NotNull(await readerSettingsRepo.GetReaderItemSettingsAsync(ReaderItemSourceKind.MangaDexSavedManga, mangaId, ct));
        LastReadState? lastRead = await readerSettingsRepo.GetLastReadStateAsync(ct);
        Assert.NotNull(lastRead);
        Assert.Equal(LastReadSourceType.MangaDex, lastRead.SourceType);
        Assert.Equal("ch-1", lastRead.ChapterKey);

        // Sticky IsCompleted: once marked completed, Reader page-turn upserts keep IsCompleted = true.
        await repo.SetChaptersCompletedAsync(mangaId, [("ch-1", 20), ("ch-2", 24)], isCompleted: true, ct);
        await repo.UpsertReadingProgressAsync(new MangaDexReadingProgress(mangaId, "ch-1", LastPageIndex: 5, TotalPages: 20, IsCompleted: false, DateTimeOffset.UtcNow), ct);
        MangaDexReadingProgress? ch1AfterTurn = await repo.GetChapterProgressAsync(mangaId, "ch-1", ct);
        Assert.NotNull(ch1AfterTurn);
        Assert.True(ch1AfterTurn.IsCompleted);
        Assert.Equal(5, ch1AfterTurn.LastPageIndex);

        // Explicit SetChaptersCompletedAsync(false) clears IsCompleted.
        await repo.SetChaptersCompletedAsync(mangaId, [("ch-2", 24)], isCompleted: false, ct);
        MangaDexReadingProgress? ch2Unread = await repo.GetChapterProgressAsync(mangaId, "ch-2", ct);
        Assert.NotNull(ch2Unread);
        Assert.False(ch2Unread.IsCompleted);
        Assert.Equal(0, ch2Unread.LastPageIndex);

        // Updates feed replacement and retrieval.
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await repo.ReplaceUpdatesForMangaAsync(
            mangaId,
            [new MangaDexUpdateEntry("ch-3", mangaId, "Frieren", null, "2", "15", "New", "en", "G1", 22, null, now, now)],
            ct);
        IReadOnlyList<MangaDexUpdateEntry> updates = await repo.GetRecentUpdatesAsync(20, ct);
        Assert.Single(updates);
        Assert.Equal("ch-3", updates[0].ChapterId);

        IReadOnlySet<string> cachedIds = await repo.GetUpdateChapterIdsForMangaAsync(mangaId, ct);
        Assert.Contains("ch-3", cachedIds);
        Assert.Single(cachedIds);

        // Unsave removes Saved row, cached Updates, and per-item Reader settings, while preserving ReadingProgress.
        await repo.UnsaveMangaAsync(mangaId, ct);
        Assert.False(await repo.IsMangaSavedAsync(mangaId, ct));
        Assert.Empty(await repo.GetRecentUpdatesAsync(20, ct));
        Assert.Null(await readerSettingsRepo.GetReaderItemSettingsAsync(ReaderItemSourceKind.MangaDexSavedManga, mangaId, ct));
        Assert.NotNull(await repo.GetChapterProgressAsync(mangaId, "ch-1", ct));

        SqliteConnection.ClearAllPools();
    }

    [Fact]
    public void MangaDexJsonParser_ParsesTagsCreatorsRelatedLinksStatisticsAndNaturalSortedCovers()
    {
        const string tagJson = """
        {
          "data": [
            { "id": "t-2", "type": "tag", "attributes": { "name": { "en": "Romance" }, "group": "genre" } },
            { "id": "t-1", "type": "tag", "attributes": { "name": { "en": "Action" }, "group": "genre" } },
            { "id": "t-3", "type": "tag", "attributes": { "name": { "en": "Oneshot" }, "group": "format" } }
          ]
        }
        """;
        IReadOnlyList<MangaDexTag> tags = MangaDexJsonParser.ParseTagList(tagJson);
        Assert.Equal(3, tags.Count);
        Assert.Equal("Oneshot", tags[0].Name); // format before genre
        Assert.Equal("Action", tags[1].Name);
        Assert.Equal("Romance", tags[2].Name);

        const string detailJson = """
        {
          "data": {
            "id": "32d76d19-8a05-4db0-9fc2-e0b0648fe9d0",
            "type": "manga",
            "attributes": {
              "title": { "en": "Solo Leveling" },
              "publicationDemographic": "shounen",
              "status": "completed",
              "contentRating": "safe",
              "tags": []
            },
            "relationships": [
              { "id": "author-uuid-1", "type": "author", "attributes": { "name": "Chugong" } },
              { "id": "artist-uuid-2", "type": "artist", "attributes": { "name": "DUBU" } },
              { "id": "rel-1", "type": "manga", "related": "sequel" },
              { "id": "rel-1", "type": "manga", "related": "sequel" },
              { "id": "rel-2", "type": "manga", "related": "side_story" }
            ]
          }
        }
        """;
        MangaDexManga manga = MangaDexJsonParser.ParseMangaDetail(detailJson);
        Assert.Equal("author-uuid-1", manga.AuthorId);
        Assert.Equal("artist-uuid-2", manga.ArtistId);
        Assert.Equal("shounen", manga.PublicationDemographic);
        Assert.NotNull(manga.RelatedManga);
        Assert.Equal(2, manga.RelatedManga.Count);
        Assert.Equal("Sequel", manga.RelatedManga[0].RelationshipDisplayLabel);
        Assert.Equal("Side Story", manga.RelatedManga[1].RelationshipDisplayLabel);

        const string statsJson = """
        {
          "result": "ok",
          "statistics": {
            "32d76d19-8a05-4db0-9fc2-e0b0648fe9d0": {
              "follows": 321423,
              "rating": { "average": 9.5, "bayesian": 9.323 }
            }
          }
        }
        """;
        MangaDexMangaStatistics? stats = MangaDexJsonParser.ParseMangaStatistics(statsJson, "32d76d19-8a05-4db0-9fc2-e0b0648fe9d0");
        Assert.NotNull(stats);
        Assert.Equal(321423, stats.Follows);
        Assert.Equal("9.32", stats.FormatRating()); // prefers bayesian

        const string statsFallbackJson = """
        {
          "result": "ok",
          "statistics": {
            "m-avg": {
              "follows": 42,
              "rating": { "average": 8.15, "bayesian": null }
            }
          }
        }
        """;
        MangaDexMangaStatistics? avgStats = MangaDexJsonParser.ParseMangaStatistics(statsFallbackJson, "m-avg");
        Assert.NotNull(avgStats);
        Assert.Equal("8.15", avgStats.FormatRating());
        Assert.Null(MangaDexJsonParser.ParseMangaStatistics(statsFallbackJson, "missing-id"));

        const string coverJson = """
        {
          "data": [
            { "id": "c-10", "attributes": { "volume": "10", "fileName": "v10.jpg", "locale": "ja" } },
            { "id": "c-none", "attributes": { "volume": null, "fileName": "none.jpg", "locale": "en" } },
            { "id": "c-2", "attributes": { "volume": "2", "fileName": "v2.jpg", "locale": "ja" } },
            { "id": "c-1", "attributes": { "volume": "1", "fileName": "v1.jpg", "locale": "ja" } }
          ]
        }
        """;
        IReadOnlyList<MangaDexCoverArt> covers = MangaDexJsonParser.ParseCoverList(coverJson, "m-1");
        Assert.Equal(["1", "2", "10", null], covers.Select(static c => c.Volume).ToArray());
    }

    [Fact]
    public void MangaDexApiClient_QueryBuilders_ConstructAccurateApiV5Urls()
    {
        var query = new MangaDexBrowseQuery(
            TitleQuery: "frieren",
            Status: "ongoing",
            PublicationDemographic: "shounen",
            ContentRatings: ["safe", "suggestive"],
            Languages: ["en", "vi"],
            IncludedTags: [new MangaDexTag("tag-inc", "Fantasy")],
            ExcludedTags: [new MangaDexTag("tag-exc", "Horror")],
            AuthorId: "author-1",
            ArtistId: "artist-2",
            SortField: MangaDexBrowseSortField.Relevance,
            SortDirection: SortDirection.Descending,
            RequireAvailableChapters: false);

        string browseUrl = MangaDexApiClient.BuildBrowseQueryUrl(query, limit: 24, offset: 0);
        Assert.Contains("order[relevance]=desc", browseUrl);
        Assert.Contains("title=frieren", browseUrl);
        Assert.Contains("status[]=ongoing", browseUrl);
        Assert.Contains("publicationDemographic[]=shounen", browseUrl);
        Assert.Contains("authors[]=author-1", browseUrl);
        Assert.Contains("artists[]=artist-2", browseUrl);
        Assert.Contains("includedTagsMode=AND", browseUrl);
        Assert.Contains("includedTags[]=tag-inc", browseUrl);
        Assert.Contains("excludedTagsMode=OR", browseUrl);
        Assert.Contains("excludedTags[]=tag-exc", browseUrl);
        Assert.Contains("availableTranslatedLanguage[]=en", browseUrl);
        Assert.DoesNotContain("hasAvailableChapters=true", browseUrl);

        // Empty query with Relevance must fall back to followedCount.
        string noQueryUrl = MangaDexApiClient.BuildBrowseQueryUrl(
            query with { TitleQuery = null, SortField = MangaDexBrowseSortField.Relevance },
            limit: 24,
            offset: 0);
        Assert.Contains("order[followedCount]=desc", noQueryUrl);
        Assert.DoesNotContain("order[relevance]", noQueryUrl);

        // Batch IDs must NOT include hasAvailableChapters=true while respecting ContentRatings.
        string batchUrl = MangaDexApiClient.BuildBatchIdsQueryUrl(["id-1", "id-2", "id-1"], ["safe"]);
        Assert.Contains("ids[]=id-1", batchUrl);
        Assert.Contains("ids[]=id-2", batchUrl);
        Assert.Contains("contentRating[]=safe", batchUrl);
        Assert.DoesNotContain("hasAvailableChapters=true", batchUrl);

        string coversUrl = MangaDexApiClient.BuildCoversQueryUrl("m-1", limit: 100);
        Assert.Equal("https://api.mangadex.org/cover?manga[]=m-1&limit=100&order[volume]=asc", coversUrl);

        string randomUrl = MangaDexApiClient.BuildRandomQueryUrl(["safe"], ["tag-inc"], ["tag-exc"]);
        Assert.Contains("/manga/random?", randomUrl);
        Assert.Contains("contentRating[]=safe", randomUrl);
        Assert.Contains("includedTags[]=tag-inc", randomUrl);
        Assert.Contains("excludedTags[]=tag-exc", randomUrl);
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
