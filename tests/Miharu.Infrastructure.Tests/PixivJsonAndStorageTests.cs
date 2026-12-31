using Microsoft.Data.Sqlite;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Infrastructure.Persistence;
using Miharu.Infrastructure.Pixiv;

namespace Miharu.Infrastructure.Tests;

public sealed class PixivJsonAndStorageTests : IAsyncLifetime
{
    private readonly string _tempDir;
    private readonly string _dbPath;
    private SqliteConnectionFactory _connectionFactory = null!;
    private SqliteDatabaseInitializer _initializer = null!;
    private SqlitePixivStorageRepository _pixivRepo = null!;

    public PixivJsonAndStorageTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"miharu-pixiv-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "miharu.db");
    }

    public async ValueTask InitializeAsync()
    {
        var pathProvider = DefaultDatabasePathProvider.ForPath(_dbPath, StorageMode.Portable);
        _connectionFactory = new SqliteConnectionFactory(pathProvider, pooling: false);
        _initializer = new SqliteDatabaseInitializer(_connectionFactory);
        await _initializer.InitializeAsync(TestContext.Current.CancellationToken);
        _pixivRepo = new SqlitePixivStorageRepository(_connectionFactory);
    }

    public ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }

        return ValueTask.CompletedTask;
    }

    [Fact]
    public void ParseTagAjaxResponse_ExtractsTranslatedNameDescriptionCoverAndTotalCount()
    {
        const string tagJson = """
            {
              "error": false,
              "message": "",
              "body": {
                "tag": "原神",
                "tagTranslation": {
                  "原神": {
                    "en": "Genshin Impact"
                  }
                },
                "pixpedia": {
                  "tag": "原神",
                  "abstract": "Open-world action RPG by HoYoverse.<br/>Features Teyvat &amp; characters.",
                  "image": "https://i.pximg.net/c/250x250_80_a2/custom-thumb/img/tag_cover.jpg"
                }
              }
            }
            """;

        const string artworksJson = """
            {
              "error": false,
              "message": "",
              "body": {
                "illustManga": {
                  "data": [],
                  "total": 608346
                }
              }
            }
            """;

        PixivTagInfo info = PixivJsonParser.ParseTagAjaxResponse("原神", tagJson, artworksJson);

        Assert.Equal("原神", info.TagName);
        Assert.Equal("Genshin Impact", info.TranslatedName);
        Assert.Equal("Open-world action RPG by HoYoverse.\nFeatures Teyvat & characters.", info.Description);
        Assert.Equal("https://i.pximg.net/c/250x250_80_a2/custom-thumb/img/tag_cover.jpg", info.CoverImageUrl);
        Assert.Equal(608346, info.TotalArtworkCount);
    }

    [Fact]
    public void ParseTagAjaxResponse_HandlesEmptyPixpediaFallbackAndThrottledResponsesGracefully()
    {
        const string emptyPixpediaJson = """
            {
              "error": false,
              "body": {
                "tag": "oc",
                "tagTranslation": { "en": "Original Character" },
                "pixpedia": []
              }
            }
            """;

        const string illustFallbackJson = """
            {
              "error": false,
              "body": {
                "illust": {
                  "total": 4200
                }
              }
            }
            """;

        PixivTagInfo partial = PixivJsonParser.ParseTagAjaxResponse("oc", emptyPixpediaJson, illustFallbackJson);
        Assert.Equal("Original Character", partial.TranslatedName);
        Assert.Null(partial.Description);
        Assert.Null(partial.CoverImageUrl);
        Assert.Equal(4200, partial.TotalArtworkCount);

        // Throttled HTML / null responses must never throw.
        PixivTagInfo degraded = PixivJsonParser.ParseTagAjaxResponse("landscape", "<html>429</html>", null);
        Assert.Equal("landscape", degraded.TagName);
        Assert.Null(degraded.TranslatedName);
        Assert.Null(degraded.TotalArtworkCount);
    }

    [Fact]
    public void ParseArtworkListResponse_HandlesSinglePageMultiPageAndUgoiraSafeguard()
    {
        const string json = """
            {
              "illusts": [
                {
                  "id": 1001,
                  "title": "Single Illust",
                  "type": "illust",
                  "caption": "Hello <b>world</b>",
                  "x_restrict": 0,
                  "page_count": 1,
                  "width": 1200,
                  "height": 1800,
                  "total_view": 500,
                  "total_bookmarks": 120,
                  "create_date": "2026-05-01T10:00:00+09:00",
                  "user": { "id": 10, "name": "Alice", "account": "alice_art" },
                  "image_urls": {
                    "square_medium": "https://i.pximg.net/1001_sq.jpg",
                    "medium": "https://i.pximg.net/1001_med.jpg",
                    "large": "https://i.pximg.net/1001_large.jpg"
                  },
                  "meta_single_page": { "original_image_url": "https://i.pximg.net/1001_orig.png" },
                  "meta_pages": [],
                  "tags": [{ "name": "scenery", "translated_name": "Scenery" }]
                },
                {
                  "id": 1002,
                  "title": "Multi Page Manga",
                  "type": "manga",
                  "x_restrict": 1,
                  "page_count": 2,
                  "user": { "id": 20, "name": "Bob", "account": "bob_art" },
                  "image_urls": { "medium": "https://i.pximg.net/1002_p0_med.jpg" },
                  "meta_pages": [
                    { "image_urls": { "square_medium": "sq0", "medium": "med0", "large": "large0", "original": "orig0" } },
                    { "image_urls": { "square_medium": "sq1", "medium": "med1", "large": "large1", "original": "orig1" } }
                  ],
                  "tags": [{ "name": "R-18" }]
                },
                {
                  "id": 1003,
                  "title": "Animated Ugoira",
                  "type": "ugoira",
                  "x_restrict": 0,
                  "page_count": 1,
                  "user": { "id": 30, "name": "Cara", "account": "cara_anim" },
                  "image_urls": {
                    "square_medium": "https://i.pximg.net/1003_sq.jpg",
                    "medium": "https://i.pximg.net/1003_med.jpg",
                    "large": "https://i.pximg.net/1003_large.jpg"
                  },
                  "meta_single_page": {},
                  "meta_pages": [],
                  "tags": []
                }
              ],
              "next_url": "https://app-api.pixiv.net/v1/illust/ranking?offset=30"
            }
            """;

        PixivArtworkPageResult result = PixivJsonParser.ParseArtworkListResponse(json);

        Assert.Equal("https://app-api.pixiv.net/v1/illust/ranking?offset=30", result.NextUrl);
        Assert.Equal(3, result.Artworks.Count);

        PixivArtwork single = result.Artworks[0];
        Assert.Equal(1, single.PageCount);
        Assert.Equal("Hello world", single.Caption);
        Assert.Equal("https://i.pximg.net/1001_orig.png", single.Pages[0].ResolveUrl(PixivReadingQuality.Original));

        PixivArtwork multi = result.Artworks[1];
        Assert.Equal(2, multi.PageCount);
        Assert.Equal(2, multi.Pages.Count);
        Assert.Equal("orig1", multi.Pages[1].ResolveUrl(PixivReadingQuality.Original));
        Assert.True(multi.IsR18);

        // Safeguard #3: ugoira falls back cleanly to static preview frame.
        PixivArtwork ugoira = result.Artworks[2];
        Assert.True(ugoira.IsUgoira);
        Assert.Single(ugoira.Pages);
        Assert.Equal("https://i.pximg.net/1003_large.jpg", ugoira.Pages[0].ResolveUrl(PixivReadingQuality.Original, isUgoira: true));

        // Age filtering: All-age (Rankings) excludes R-18; R-18 keeps only x_restrict > 0.
        IReadOnlyList<PixivArtwork> allAgeOnly = PixivApiClient.FilterByAge(result.Artworks, PixivAgeFilter.AllAge);
        Assert.Equal(2, allAgeOnly.Count);
        Assert.All(allAgeOnly, static a => Assert.Equal(0, a.XRestrict));

        IReadOnlyList<PixivArtwork> r18Only = PixivApiClient.FilterByAge(result.Artworks, PixivAgeFilter.R18);
        Assert.Single(r18Only);
        Assert.All(r18Only, static a => Assert.True(a.XRestrict > 0));

        Assert.Equal("scenery", PixivApiClient.BuildSearchWord("scenery", null));
        Assert.Equal("scenery", PixivApiClient.BuildSearchWord("scenery", PixivAgeFilter.AllAge));
        Assert.Equal("scenery R-18", PixivApiClient.BuildSearchWord("scenery", PixivAgeFilter.R18));
        Assert.Equal("scenery R-18", PixivApiClient.BuildSearchWord("scenery R-18", PixivAgeFilter.R18));
    }

    [Fact]
    public async ValueTask MigrationV004_IsIdempotentAndIsolatedFromLocalLibraryTables()
    {
        var ct = TestContext.Current.CancellationToken;
        await _initializer.InitializeAsync(ct);

        await using var conn = await _connectionFactory.OpenConnectionAsync(ct);
        long pixivTables;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('PixivSavedArtworks', 'PixivSavedArtists', 'PixivFavoriteTags');";
            pixivTables = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
        }

        long localSeriesCount;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM Series;";
            localSeriesCount = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
        }

        Assert.Equal(3, pixivTables);
        Assert.Equal(0, localSeriesCount);
    }

    [Fact]
    public async ValueTask SqlitePixivStorageRepository_SavedArtworksArtistsAndTagsCrud()
    {
        var ct = TestContext.Current.CancellationToken;
        DateTimeOffset t1 = new(2026, 5, 1, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset t2 = new(2026, 5, 2, 10, 0, 0, TimeSpan.Zero);

        // 1. Saved Artworks CRUD
        var art1 = new PixivSavedArtworkRecord(101, "Art One", 500, "Artist A", "https://i.pximg.net/101.jpg", 1, 0, t1);
        var art2 = new PixivSavedArtworkRecord(202, "Art Two", 600, "Artist B", "https://i.pximg.net/202.jpg", 5, 1, t2);
        await _pixivRepo.SaveArtworkAsync(art1, ct);
        await _pixivRepo.SaveArtworkAsync(art2, ct);

        Assert.True(await _pixivRepo.IsArtworkSavedAsync(101, ct));
        Assert.False(await _pixivRepo.IsArtworkSavedAsync(999, ct));

        IReadOnlyList<PixivSavedArtworkRecord> savedArts = await _pixivRepo.GetSavedArtworksAsync(ct);
        Assert.Equal(2, savedArts.Count);
        Assert.Equal(202, savedArts[0].ArtworkId); // Ordered newest first
        Assert.Equal(101, savedArts[1].ArtworkId);

        // Upsert updates existing artwork title/page count
        await _pixivRepo.SaveArtworkAsync(art1 with { Title = "Art One Updated", PageCount = 3 }, ct);
        savedArts = await _pixivRepo.GetSavedArtworksAsync(ct);
        Assert.Equal(2, savedArts.Count);
        Assert.Equal("Art One Updated", savedArts.Single(a => a.ArtworkId == 101).Title);
        Assert.Equal(3, savedArts.Single(a => a.ArtworkId == 101).PageCount);

        await _pixivRepo.RemoveSavedArtworkAsync(101, ct);
        Assert.False(await _pixivRepo.IsArtworkSavedAsync(101, ct));
        Assert.Single(await _pixivRepo.GetSavedArtworkIdsAsync(ct));

        // 2. Saved Artists CRUD
        var artist1 = new PixivSavedArtistRecord(500, "Artist A", "artist_a", "https://i.pximg.net/av1.jpg", t1);
        var artist2 = new PixivSavedArtistRecord(600, "Artist B", "artist_b", null, t2);
        await _pixivRepo.SaveArtistAsync(artist1, ct);
        await _pixivRepo.SaveArtistAsync(artist2, ct);

        Assert.True(await _pixivRepo.IsArtistSavedAsync(500, ct));
        IReadOnlyList<PixivSavedArtistRecord> savedArtists = await _pixivRepo.GetSavedArtistsAsync(ct);
        Assert.Equal(2, savedArtists.Count);
        Assert.Equal(600, savedArtists[0].ArtistId);

        await _pixivRepo.RemoveSavedArtistAsync(600, ct);
        Assert.False(await _pixivRepo.IsArtistSavedAsync(600, ct));
        Assert.Single(await _pixivRepo.GetSavedArtistIdsAsync(ct));

        // 3. Favorite Tags CRUD (case-insensitive dedup)
        await _pixivRepo.AddFavoriteTagAsync(new PixivFavoriteTagRecord("Landscape", "Scenery", t1), ct);
        await _pixivRepo.AddFavoriteTagAsync(new PixivFavoriteTagRecord("landscape", null, t2), ct);

        Assert.True(await _pixivRepo.IsTagFavoritedAsync("LANDSCAPE", ct));
        IReadOnlyList<PixivFavoriteTagRecord> favTags = await _pixivRepo.GetFavoriteTagsAsync(ct);
        Assert.Single(favTags);
        Assert.Equal("Scenery", favTags[0].TranslatedName); // Preserved existing translation on null upsert

        await _pixivRepo.RemoveFavoriteTagAsync("landscape", ct);
        Assert.False(await _pixivRepo.IsTagFavoritedAsync("Landscape", ct));
        Assert.Empty(await _pixivRepo.GetFavoriteTagNamesAsync(ct));
    }

    [Fact]
    public async ValueTask PixivOnlinePageProvider_ResolvesQualityUrlsWithoutLocalDiskAccess()
    {
        var artwork = new PixivArtwork(
            Id: 777,
            Title: "Test Multi",
            Caption: string.Empty,
            Artist: new PixivArtistSummary(1, "Artist", "artist"),
            ThumbnailUrl: "thumb",
            Pages:
            [
                new PixivPageImageUrls("sq0", "med0", "large0", "orig0"),
                new PixivPageImageUrls("sq1", "med1", "large1", "orig1")
            ],
            Tags: [],
            PageCount: 2,
            Width: 1000,
            Height: 1500,
            TotalView: 10,
            TotalBookmarks: 5,
            XRestrict: 0,
            CreatedAtUtc: DateTimeOffset.UtcNow);

        var stubClient = new StubPixivImageClient();
        var fastProvider = new PixivOnlinePageProvider(artwork, PixivReadingQuality.Fast, stubClient);
        var origProvider = new PixivOnlinePageProvider(artwork, PixivReadingQuality.Original, stubClient);

        IReadOnlyList<PageEntry> fastPages = await fastProvider.GetPagesAsync(TestContext.Current.CancellationToken);
        IReadOnlyList<PageEntry> origPages = await origProvider.GetPagesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["med0", "med1"], fastPages.Select(static p => p.RelativePath).ToArray());
        Assert.Equal(["orig0", "orig1"], origPages.Select(static p => p.RelativePath).ToArray());
    }

    [Fact]
    public async ValueTask SearchAndTagInfo_AllIncludesSfwAndR18_R18FiltersToR18Only()
    {
        const string mixedSearchJson = """
            {
              "illusts": [
                {
                  "id": 2001,
                  "title": "SFW Art",
                  "type": "illust",
                  "x_restrict": 0,
                  "page_count": 1,
                  "user": { "id": 1, "name": "A", "account": "a" },
                  "image_urls": { "medium": "https://i.pximg.net/2001.jpg" },
                  "meta_single_page": {},
                  "meta_pages": [],
                  "tags": []
                },
                {
                  "id": 2002,
                  "title": "R18 Art",
                  "type": "illust",
                  "x_restrict": 1,
                  "page_count": 1,
                  "user": { "id": 2, "name": "B", "account": "b" },
                  "image_urls": { "medium": "https://i.pximg.net/2002.jpg" },
                  "meta_single_page": {},
                  "meta_pages": [],
                  "tags": []
                }
              ],
              "next_url": null
            }
            """;

        const string tagJson = """{ "error": false, "body": { "tag": "test", "pixpedia": [] } }""";
        const string artworksCountJson = """{ "error": false, "body": { "illustManga": { "total": 123 } } }""";

        var requestedUrls = new List<string>();
        using var appClient = new HttpClient(new StubHttpMessageHandler(req =>
        {
            requestedUrls.Add(req.RequestUri!.AbsoluteUri);
            return mixedSearchJson;
        }));
        using var webClient = new HttpClient(new StubHttpMessageHandler(req =>
        {
            string url = req.RequestUri!.AbsoluteUri;
            requestedUrls.Add(url);
            return url.Contains("/ajax/search/tags/", StringComparison.Ordinal) ? tagJson : artworksCountJson;
        }));
        using var apiClient = new PixivApiClient(new StubPixivAuthService(), appClient, webClient);

        CancellationToken ct = TestContext.Current.CancellationToken;

        // Search "All" (null): keeps raw query and returns both SFW and R-18 artworks.
        PixivArtworkPageResult allResult = await apiClient.SearchArtworksAsync("landscape", PixivSearchScope.Tags, ageFilter: null, cancellationToken: ct);
        Assert.Equal(2, allResult.Artworks.Count);
        Assert.Contains(allResult.Artworks, static a => a.XRestrict == 0);
        Assert.Contains(allResult.Artworks, static a => a.XRestrict > 0);
        Assert.Contains("word=landscape&", requestedUrls[^1], StringComparison.Ordinal);

        // Search "R-18": appends R-18 to query and returns R-18 artworks only.
        PixivArtworkPageResult r18Result = await apiClient.SearchArtworksAsync("landscape", PixivSearchScope.Tags, ageFilter: PixivAgeFilter.R18, cancellationToken: ct);
        Assert.Single(r18Result.Artworks);
        Assert.Equal(2002, r18Result.Artworks[0].Id);
        Assert.Contains("word=landscape%20R-18&", requestedUrls[^1], StringComparison.Ordinal);

        // Tag info "All" (null) uses mode=all; "R-18" uses mode=r18.
        _ = await apiClient.GetTagInfoAsync("landscape", ageFilter: null, cancellationToken: ct);
        Assert.Contains(requestedUrls, static u => u.Contains("/ajax/search/artworks/landscape?", StringComparison.Ordinal) && u.Contains("mode=all", StringComparison.Ordinal));

        requestedUrls.Clear();
        _ = await apiClient.GetTagInfoAsync("landscape", ageFilter: PixivAgeFilter.R18, cancellationToken: ct);
        Assert.Contains(requestedUrls, static u => u.Contains("/ajax/search/artworks/landscape?", StringComparison.Ordinal) && u.Contains("mode=r18", StringComparison.Ordinal));
    }

    [Fact]
    public async ValueTask GetRelatedArtworksAsync_UsesV2EndpointFollowsNextUrlAndParsesRelatedPayload()
    {
        const string relatedPage1Json = """
            {
              "illusts": [
                {
                  "id": 9001,
                  "title": "Related Visible Multi",
                  "type": "illust",
                  "visible": true,
                  "x_restrict": 0,
                  "page_count": 2,
                  "user": { "id": 51, "name": "Artist One", "account": "artist_one" },
                  "image_urls": {
                    "square_medium": "https://i.pximg.net/sq9001.jpg",
                    "medium": "https://i.pximg.net/med9001.jpg",
                    "large": "https://i.pximg.net/lg9001.jpg"
                  },
                  "meta_single_page": {},
                  "meta_pages": [
                    { "image_urls": { "square_medium": "sq0", "medium": "med0", "large": "lg0", "original": "orig0" } },
                    { "image_urls": { "square_medium": "sq1", "medium": "med1", "large": "lg1", "original": "orig1" } }
                  ],
                  "tags": [{ "name": "Original", "translated_name": "Original" }]
                },
                {
                  "id": 9002,
                  "title": "Hidden Related",
                  "type": "illust",
                  "visible": false,
                  "x_restrict": 0,
                  "page_count": 1,
                  "user": { "id": 52, "name": "Artist Two", "account": "artist_two" },
                  "image_urls": { "medium": "https://i.pximg.net/med9002.jpg" },
                  "meta_single_page": {},
                  "meta_pages": [],
                  "tags": []
                },
                {
                  "id": 9003,
                  "title": "Related Ugoira",
                  "type": "ugoira",
                  "visible": true,
                  "x_restrict": 0,
                  "page_count": 1,
                  "user": { "id": 53, "name": "Artist Three", "account": "artist_three" },
                  "image_urls": {
                    "medium": "https://i.pximg.net/med9003.jpg",
                    "large": "https://i.pximg.net/lg9003.jpg"
                  },
                  "meta_single_page": {},
                  "meta_pages": [],
                  "tags": []
                }
              ],
              "next_url": "https://app-api.pixiv.net/v2/illust/related?filter=for_ios&illust_id=123456&offset=30"
            }
            """;

        const string relatedPage2Json = """
            {
              "illusts": [
                {
                  "id": 9004,
                  "title": "Related Page Two",
                  "type": "illust",
                  "visible": true,
                  "x_restrict": 0,
                  "page_count": 1,
                  "user": { "id": 54, "name": "Artist Four", "account": "artist_four" },
                  "image_urls": { "medium": "https://i.pximg.net/med9004.jpg" },
                  "meta_single_page": { "original_image_url": "https://i.pximg.net/orig9004.png" },
                  "meta_pages": [],
                  "tags": []
                }
              ],
              "next_url": null
            }
            """;

        var requestedUrls = new List<string>();
        using var appClient = new HttpClient(new StubHttpMessageHandler(req =>
        {
            string url = req.RequestUri!.AbsoluteUri;
            requestedUrls.Add(url);
            return url.Contains("offset=30", StringComparison.Ordinal) ? relatedPage2Json : relatedPage1Json;
        }));
        using var webClient = new HttpClient(new StubHttpMessageHandler(_ => "{}"));
        using var apiClient = new PixivApiClient(new StubPixivAuthService(), appClient, webClient);

        CancellationToken ct = TestContext.Current.CancellationToken;

        PixivArtworkPageResult page1 = await apiClient.GetRelatedArtworksAsync(123456, cancellationToken: ct);
        Assert.Equal("https://app-api.pixiv.net/v2/illust/related?illust_id=123456&filter=for_ios", requestedUrls[0]);
        Assert.Equal(2, page1.Artworks.Count); // Invisible item 9002 skipped
        Assert.Equal(9001, page1.Artworks[0].Id);
        Assert.Equal(2, page1.Artworks[0].Pages.Count);
        Assert.Equal(9003, page1.Artworks[1].Id);
        Assert.True(page1.Artworks[1].IsUgoira);
        Assert.Equal("https://app-api.pixiv.net/v2/illust/related?filter=for_ios&illust_id=123456&offset=30", page1.NextUrl);

        PixivArtworkPageResult page2 = await apiClient.GetRelatedArtworksAsync(123456, page1.NextUrl, ct);
        Assert.Equal(page1.NextUrl, requestedUrls[1]);
        Assert.Single(page2.Artworks);
        Assert.Equal(9004, page2.Artworks[0].Id);
        Assert.Null(page2.NextUrl);
    }

    [Fact]
    public async ValueTask GetRecommendedArtworksAsync_UsesOfficialEndpointFollowsNextUrlAndFiltersR18ClientSide()
    {
        const string recommendedPage1Json = """
            {
              "illusts": [
                {
                  "id": 7001,
                  "title": "Recommended Safe",
                  "type": "illust",
                  "visible": true,
                  "x_restrict": 0,
                  "page_count": 1,
                  "user": { "id": 11, "name": "Safe Artist", "account": "safe_artist" },
                  "image_urls": {
                    "square_medium": "https://i.pximg.net/sq7001.jpg",
                    "medium": "https://i.pximg.net/med7001.jpg",
                    "large": "https://i.pximg.net/lg7001.jpg"
                  },
                  "meta_single_page": { "original_image_url": "https://i.pximg.net/orig7001.jpg" },
                  "meta_pages": [],
                  "tags": [{ "name": "scenery", "translated_name": "scenery" }]
                },
                {
                  "id": 7002,
                  "title": "Recommended R18",
                  "type": "illust",
                  "visible": true,
                  "x_restrict": 1,
                  "page_count": 1,
                  "user": { "id": 12, "name": "Adult Artist", "account": "adult_artist" },
                  "image_urls": {
                    "square_medium": "https://i.pximg.net/sq7002.jpg",
                    "medium": "https://i.pximg.net/med7002.jpg",
                    "large": "https://i.pximg.net/lg7002.jpg"
                  },
                  "meta_single_page": { "original_image_url": "https://i.pximg.net/orig7002.jpg" },
                  "meta_pages": [],
                  "tags": [{ "name": "R-18", "translated_name": "R-18" }]
                }
              ],
              "next_url": "https://app-api.pixiv.net/v1/illust/recommended?content_type=illust&include_ranking_illusts=false&filter=for_ios&offset=30"
            }
            """;

        const string recommendedPage2Json = """
            {
              "illusts": [
                {
                  "id": 7003,
                  "title": "Recommended Page 2 R18",
                  "type": "illust",
                  "visible": true,
                  "x_restrict": 1,
                  "page_count": 1,
                  "user": { "id": 13, "name": "Page Two", "account": "page_two" },
                  "image_urls": {
                    "square_medium": "https://i.pximg.net/sq7003.jpg",
                    "medium": "https://i.pximg.net/med7003.jpg",
                    "large": "https://i.pximg.net/lg7003.jpg"
                  },
                  "meta_single_page": { "original_image_url": "https://i.pximg.net/orig7003.jpg" },
                  "meta_pages": [],
                  "tags": []
                }
              ],
              "next_url": null
            }
            """;

        var requestedUrls = new List<string>();
        using var appClient = new HttpClient(new StubHttpMessageHandler(req =>
        {
            string url = req.RequestUri!.AbsoluteUri;
            requestedUrls.Add(url);
            return url.Contains("offset=30", StringComparison.Ordinal) ? recommendedPage2Json : recommendedPage1Json;
        }));
        using var webClient = new HttpClient(new StubHttpMessageHandler(_ => "{}"));
        using var apiClient = new PixivApiClient(new StubPixivAuthService(), appClient, webClient);

        CancellationToken ct = TestContext.Current.CancellationToken;

        // All (null) returns both SFW and R-18 items from official endpoint.
        PixivArtworkPageResult allPage = await apiClient.GetRecommendedArtworksAsync(ageFilter: null, cancellationToken: ct);
        Assert.Equal("https://app-api.pixiv.net/v1/illust/recommended?content_type=illust&include_ranking_illusts=false&filter=for_ios", requestedUrls[0]);
        Assert.Equal(2, allPage.Artworks.Count);
        Assert.NotNull(allPage.NextUrl);

        // R-18 filters client-side via x_restrict > 0 and preserves next_url pagination.
        PixivArtworkPageResult r18Page1 = await apiClient.GetRecommendedArtworksAsync(PixivAgeFilter.R18, cancellationToken: ct);
        Assert.Single(r18Page1.Artworks);
        Assert.Equal(7002, r18Page1.Artworks[0].Id);
        Assert.Equal(allPage.NextUrl, r18Page1.NextUrl);

        // Pagination passes next_url verbatim.
        PixivArtworkPageResult r18Page2 = await apiClient.GetRecommendedArtworksAsync(PixivAgeFilter.R18, r18Page1.NextUrl, ct);
        Assert.Equal(r18Page1.NextUrl, requestedUrls[2]);
        Assert.Single(r18Page2.Artworks);
        Assert.Equal(7003, r18Page2.Artworks[0].Id);
        Assert.Null(r18Page2.NextUrl);
    }

    private sealed class StubPixivImageClient : IPixivImageClient
    {
        public Task<Stream> OpenImageStreamAsync(string imageUrl, CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream>(new MemoryStream([1, 2, 3, 4]));

        public async Task<long> DownloadImageToFileAsync(
            string imageUrl,
            string destinationPath,
            Action<long>? onBytesReceived = null,
            CancellationToken cancellationToken = default)
        {
            byte[] payload = [1, 2, 3, 4];
            await File.WriteAllBytesAsync(destinationPath, payload, cancellationToken).ConfigureAwait(false);
            onBytesReceived?.Invoke(payload.Length);
            return payload.Length;
        }
    }

    private sealed class StubPixivAuthService : IPixivAuthService
    {
        public bool HasRefreshToken => true;
        public string? CurrentUserName => "Tester";
        public void ConfigureRefreshToken(string? refreshToken) { }
        public Task<PixivAuthValidationResult> ValidateRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PixivAuthValidationResult(true, "Tester", 1, refreshToken, null));
        public Task<string> GetValidAccessTokenAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult("stub-token");
        public void InvalidateAccessToken() { }
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, string> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(responder(request), System.Text.Encoding.UTF8, "application/json")
            };
            return Task.FromResult(response);
        }
    }
}
