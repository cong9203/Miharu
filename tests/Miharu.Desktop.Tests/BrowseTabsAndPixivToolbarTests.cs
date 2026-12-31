using Miharu.Core.Abstractions;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Desktop.ViewModels;
using Miharu.Infrastructure.Downloads;

namespace Miharu.Desktop.Tests;

public sealed class BrowseTabsAndPixivToolbarTests
{
    [Fact]
    public void PixivBrowseTab_OrdersBrowseFirst_AndDefaultsToRecommended()
    {
        Assert.Equal(0, (int)PixivBrowseTab.Browse);
        Assert.Equal(1, (int)PixivBrowseTab.Saved);
        Assert.Equal(2, (int)PixivBrowseTab.Following);
        Assert.Equal(3, (int)PixivBrowseTab.FavoriteTags);

        var api = new StubPixivApiClient();
        var auth = new StubPixivAuthService(hasToken: false);
        var storage = new StubPixivStorageRepository();
        using var loader = new PixivRemoteImageLoader(new StubPixivImageClient(), new StubColorExtractor());
        var theme = new ThemeService();
        var sync = new PixivDataSyncBus();

        using var browseVm = new PixivRankingsViewModel(
            api, auth, storage, loader, theme, sync,
            openArtwork: static (_, _) => { },
            readArtwork: static (_, _) => { },
            openPixivSettings: static () => { });

        Assert.Equal(PixivBrowseFeed.Recommended, browseVm.SelectedFeed);
        Assert.Equal("Recommended", browseVm.SelectedFeedLabel);
        Assert.Equal("All", browseVm.SelectedRatingLabel);
        Assert.Equal(["Recommended", "Daily", "Weekly", "Monthly"], browseVm.BrowseFeedOptions);
        Assert.Equal(["All", "R-18"], browseVm.BrowseRatingOptions);

        // Switching to Daily swaps Rating options to All-age / R-18.
        browseVm.SetFeedFromLabel("Daily");
        Assert.Equal(PixivBrowseFeed.Daily, browseVm.SelectedFeed);
        Assert.Equal(["All-age", "R-18"], browseVm.BrowseRatingOptions);
        Assert.Equal("All-age", browseVm.SelectedRatingLabel);

        // Monthly + R-18 steps back to Weekly and updates SelectedFeedLabel immediately.
        browseVm.SetFeedFromLabel("Monthly");
        Assert.Equal(PixivBrowseFeed.Monthly, browseVm.SelectedFeed);
        browseVm.SetRatingFromLabel("R-18");
        Assert.Equal(PixivBrowseFeed.Weekly, browseVm.SelectedFeed);
        Assert.Equal("Weekly", browseVm.SelectedFeedLabel);
        Assert.Equal("R-18", browseVm.SelectedRatingLabel);

        // Ignoring null/empty values avoids blanking ComboBox or resetting state.
        browseVm.SetFeedFromLabel(null);
        browseVm.SetRatingFromLabel(null);
        Assert.Equal("Weekly", browseVm.SelectedFeedLabel);
        Assert.Equal("R-18", browseVm.SelectedRatingLabel);
    }

    [Fact]
    public async ValueTask PixivBrowse_SignedOut_NeverCallsRecommendedEndpoint()
    {
        var api = new StubPixivApiClient();
        var auth = new StubPixivAuthService(hasToken: false);
        var storage = new StubPixivStorageRepository();
        using var loader = new PixivRemoteImageLoader(new StubPixivImageClient(), new StubColorExtractor());
        var theme = new ThemeService();
        var sync = new PixivDataSyncBus();

        using var browseVm = new PixivRankingsViewModel(
            api, auth, storage, loader, theme, sync,
            openArtwork: static (_, _) => { },
            readArtwork: static (_, _) => { },
            openPixivSettings: static () => { });

        await browseVm.RefreshAsync();

        Assert.True(browseVm.RequiresAuth);
        Assert.Equal(0, api.RecommendedCalls);
    }

    [Fact]
    public async ValueTask PixivBrowse_RecommendedR18_AutoAdvancesAtMostTwoExtraPagesAndKeepsLoadMore()
    {
        var api = new StubPixivApiClient
        {
            RecommendedHandler = (ageFilter, nextUrl) =>
            {
                string next = nextUrl is null
                    ? "https://app-api.pixiv.net/v1/illust/recommended?offset=30"
                    : nextUrl.Contains("offset=30", StringComparison.Ordinal)
                        ? "https://app-api.pixiv.net/v1/illust/recommended?offset=60"
                        : "https://app-api.pixiv.net/v1/illust/recommended?offset=90";
                return new PixivArtworkPageResult([], next);
            }
        };
        var auth = new StubPixivAuthService(hasToken: true);
        var storage = new StubPixivStorageRepository();
        using var loader = new PixivRemoteImageLoader(new StubPixivImageClient(), new StubColorExtractor());
        var theme = new ThemeService();
        var sync = new PixivDataSyncBus();

        using var browseVm = new PixivRankingsViewModel(
            api, auth, storage, loader, theme, sync,
            openArtwork: static (_, _) => { },
            readArtwork: static (_, _) => { },
            openPixivSettings: static () => { });

        browseVm.SetRatingFromLabel("R-18");
        await browseVm.RefreshAsync();

        // Page 1 + 2 bounded auto-advance pages = 3 calls max, with Load More still available.
        Assert.Equal(3, api.RecommendedCalls);
        Assert.True(browseVm.CanLoadMore);
        Assert.True(browseVm.ShowEmptyState);
    }

    [Fact]
    public void PixivViewModel_UnifiedSearch_KeepsBrowseSelectedAndExitsBackToBrowseFeed()
    {
        var api = new StubPixivApiClient();
        var auth = new StubPixivAuthService(hasToken: false);
        var storage = new StubPixivStorageRepository();
        using var loader = new PixivRemoteImageLoader(new StubPixivImageClient(), new StubColorExtractor());
        var theme = new ThemeService();
        var sync = new PixivDataSyncBus();

        using var saved = new PixivSavedViewModel(storage, api, auth, loader, theme, sync, static (_, _) => { }, static (_, _) => { }, static (_, _) => { }, static () => { });
        using var following = new PixivFollowingViewModel(api, auth, storage, loader, theme, sync, static (_, _) => { }, static (_, _) => { }, static () => { });
        using var favTags = new PixivFavoriteTagsViewModel(storage, api, auth, loader, theme, sync, static (_, _) => { }, static (_, _) => { }, static () => { });
        using var browse = new PixivRankingsViewModel(api, auth, storage, loader, theme, sync, static (_, _) => { }, static (_, _) => { }, static () => { });
        using var search = new PixivSearchViewModel(api, auth, storage, loader, theme, sync, static (_, _) => { }, static (_, _) => { }, static (_, _) => { }, static () => { });
        using var pixivVm = new PixivViewModel(saved, following, favTags, browse, search, theme, static () => { });

        Assert.Equal(PixivBrowseTab.Browse, pixivVm.ActiveTab);
        Assert.True(pixivVm.IsBrowseSelected);
        Assert.True(pixivVm.IsBrowseVisible);
        Assert.False(pixivVm.IsSearchVisible);
        Assert.Equal("Back to Browse", pixivVm.BackLabel);

        // Submitting a search switches to Browse search mode while keeping Browse highlighted.
        pixivVm.SubmitSearch("landscape", PixivSearchScope.Tags);
        Assert.Equal(PixivBrowseTab.Browse, pixivVm.ActiveTab);
        Assert.True(pixivVm.IsBrowseSelected);
        Assert.False(pixivVm.IsBrowseVisible);
        Assert.True(pixivVm.IsSearchVisible);
        Assert.Equal("Search results for 'landscape'", search.HeaderTitle);

        // Clicking Browse exits search mode back to Browse feed.
        pixivVm.SelectBrowseTabCommand.Execute(null);
        Assert.False(pixivVm.IsSearchActive);
        Assert.True(pixivVm.IsBrowseSelected);
        Assert.True(pixivVm.IsBrowseVisible);
        Assert.False(pixivVm.IsSearchVisible);
    }

    [Fact]
    public void MangaDexViewModel_DefaultsToBrowseTab()
    {
        string tempSettings = Path.Combine(Path.GetTempPath(), $"miharu-md-test-{Guid.NewGuid():N}.json");
        try
        {
            var settingsService = new AppSettingsService(tempSettings);
            var theme = new ThemeService();
            var sync = new MangaDexDataSyncBus();
            using var imageLoader = new MangaDexRemoteImageLoader(new StubMangaDexImageClient(), new StubColorExtractor());

            // Verify MangaDexViewModel starts on Browse.
            var storage = new StubMangaDexStorageRepository();
            var api = new StubMangaDexApiClient();
            using var queueService = new DownloadQueueService(
                new StubDownloadQueueRepository(),
                [],
                new StubDownloadPostProcessor(),
                static () => new DownloadRuntimeSettings(
                    Path.GetTempPath(),
                    DownloadFileNamingFormat.Original,
                    GenerateComicInfoXml: false,
                    MaxConcurrentDownloads: 1,
                    new DownloadSourceRule(DownloadOutputFormat.Cbz, "{Artist}/{Title}"),
                    new DownloadSourceRule(DownloadOutputFormat.Cbz, "{Title}/{Chapter}"),
                    new DownloadSourceRule(DownloadOutputFormat.Cbz, "{Artist}/{Title}"),
                    new DownloadSourceRule(DownloadOutputFormat.Cbz, "{Site}/{Title}")));
            using var downloadBridge = new MangaDexDownloadBridge(queueService);
            using var vm = new MangaDexViewModel(
                api, imageLoader, storage, sync, downloadBridge, settingsService, theme,
                static _ => { },
                static _ => { });

            Assert.Equal(MangaDexBrowseTab.Browse, vm.ActiveTab);
            Assert.True(vm.IsBrowseSelected);
            Assert.False(vm.IsSavedSelected);
            Assert.False(vm.IsUpdatesSelected);
        }
        finally
        {
            if (File.Exists(tempSettings))
            {
                File.Delete(tempSettings);
            }
        }
    }

    private sealed class StubColorExtractor : IDominantColorExtractor
    {
        public string ExtractDominantColorHex(Stream imageStream) => "#3B82F6";
    }

    private sealed class StubPixivAuthService(bool hasToken) : IPixivAuthService
    {
        public bool HasRefreshToken => hasToken;
        public string? CurrentUserName => hasToken ? "Tester" : null;
        public void ConfigureRefreshToken(string? refreshToken) { }
        public Task<PixivAuthValidationResult> ValidateRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PixivAuthValidationResult(hasToken, CurrentUserName, 1, null, null));
        public Task<string> GetValidAccessTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult("token");
        public void InvalidateAccessToken() { }
    }

    private sealed class StubPixivApiClient : IPixivApiClient
    {
        public int RecommendedCalls { get; private set; }
        public Func<PixivAgeFilter?, string?, PixivArtworkPageResult>? RecommendedHandler { get; set; }

        public Task<PixivArtworkPageResult> GetRecommendedArtworksAsync(PixivAgeFilter? ageFilter = null, string? nextUrl = null, CancellationToken cancellationToken = default)
        {
            RecommendedCalls++;
            return Task.FromResult(RecommendedHandler?.Invoke(ageFilter, nextUrl) ?? new PixivArtworkPageResult([], null));
        }

        public Task<PixivArtworkPageResult> GetFollowingArtworksAsync(string? nextUrl = null, CancellationToken cancellationToken = default) => Task.FromResult(new PixivArtworkPageResult([], null));
        public Task<PixivArtworkPageResult> GetRankingsAsync(PixivAgeFilter ageFilter, PixivRankingPeriod period, string? nextUrl = null, CancellationToken cancellationToken = default) => Task.FromResult(new PixivArtworkPageResult([], null));
        public Task<PixivArtworkPageResult> SearchArtworksAsync(string query, PixivSearchScope scope, PixivAgeFilter? ageFilter = null, string? nextUrl = null, CancellationToken cancellationToken = default) => Task.FromResult(new PixivArtworkPageResult([], null));
        public Task<PixivArtistSearchResult> SearchArtistsAsync(string query, string? nextUrl = null, CancellationToken cancellationToken = default) => Task.FromResult(new PixivArtistSearchResult([], [], null));
        public Task<PixivArtwork> GetArtworkDetailAsync(long artworkId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PixivArtworkPageResult> GetRelatedArtworksAsync(long artworkId, string? nextUrl = null, CancellationToken cancellationToken = default) => Task.FromResult(new PixivArtworkPageResult([], null));
        public Task<PixivArtistProfile> GetArtistProfileAsync(long artistId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PixivArtworkPageResult> GetArtistArtworksAsync(long artistId, string? nextUrl = null, CancellationToken cancellationToken = default) => Task.FromResult(new PixivArtworkPageResult([], null));
        public Task<PixivTagInfo> GetTagInfoAsync(string tagName, PixivAgeFilter? ageFilter = null, CancellationToken cancellationToken = default) => Task.FromResult(new PixivTagInfo(tagName, null, null, null, null));
    }

    private sealed class StubPixivImageClient : IPixivImageClient
    {
        public Task<Stream> OpenImageStreamAsync(string imageUrl, CancellationToken cancellationToken = default) => Task.FromResult<Stream>(new MemoryStream());
        public Task<long> DownloadImageToFileAsync(string imageUrl, string destinationPath, Action<long>? onBytesReceived = null, CancellationToken cancellationToken = default) => Task.FromResult(0L);
    }

    private sealed class StubPixivStorageRepository : IPixivStorageRepository
    {
        public Task<IReadOnlyList<PixivSavedArtworkRecord>> GetSavedArtworksAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<PixivSavedArtworkRecord>>([]);
        public Task<IReadOnlySet<long>> GetSavedArtworkIdsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlySet<long>>(new HashSet<long>());
        public Task<bool> IsArtworkSavedAsync(long artworkId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task SaveArtworkAsync(PixivSavedArtworkRecord record, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RemoveSavedArtworkAsync(long artworkId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<PixivSavedArtistRecord>> GetSavedArtistsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<PixivSavedArtistRecord>>([]);
        public Task<IReadOnlySet<long>> GetSavedArtistIdsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlySet<long>>(new HashSet<long>());
        public Task<bool> IsArtistSavedAsync(long artistId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task SaveArtistAsync(PixivSavedArtistRecord record, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RemoveSavedArtistAsync(long artistId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<PixivFavoriteTagRecord>> GetFavoriteTagsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<PixivFavoriteTagRecord>>([]);
        public Task<IReadOnlySet<string>> GetFavoriteTagNamesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());
        public Task<bool> IsTagFavoritedAsync(string tagName, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddFavoriteTagAsync(PixivFavoriteTagRecord record, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RemoveFavoriteTagAsync(string tagName, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubMangaDexImageClient : IMangaDexImageClient
    {
        public Task<Stream> OpenImageStreamAsync(string imageUrl, CancellationToken cancellationToken = default) => Task.FromResult<Stream>(new MemoryStream());
        public Task<long> DownloadImageToFileAsync(string imageUrl, string destinationPath, Action<long>? onBytesReceived = null, CancellationToken cancellationToken = default) => Task.FromResult(0L);
    }

    private sealed class StubMangaDexApiClient : IMangaDexApiClient
    {
        public Task<MangaDexPagedResult<MangaDexManga>> GetLatestMangaAsync(IReadOnlyList<string> languages, IReadOnlyList<string> contentRatings, int limit = 24, int offset = 0, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MangaDexPagedResult<MangaDexManga>([], 0, limit, offset));
        public Task<MangaDexPagedResult<MangaDexManga>> GetPopularMangaAsync(IReadOnlyList<string> languages, IReadOnlyList<string> contentRatings, int limit = 24, int offset = 0, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MangaDexPagedResult<MangaDexManga>([], 0, limit, offset));
        public Task<MangaDexPagedResult<MangaDexManga>> SearchMangaAsync(string query, string? statusFilter, IReadOnlyList<string> languages, IReadOnlyList<string> contentRatings, int limit = 24, int offset = 0, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MangaDexPagedResult<MangaDexManga>([], 0, limit, offset));
        public Task<IReadOnlyList<MangaDexTag>> GetTagsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MangaDexTag>>([]);
        public Task<MangaDexPagedResult<MangaDexManga>> BrowseMangaAsync(MangaDexBrowseQuery query, int limit = 24, int offset = 0, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MangaDexPagedResult<MangaDexManga>([], 0, limit, offset));
        public Task<IReadOnlyList<MangaDexManga>> GetMangaByIdsAsync(IReadOnlyList<string> mangaIds, IReadOnlyList<string> contentRatings, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MangaDexManga>>([]);
        public Task<MangaDexMangaStatistics?> GetMangaStatisticsAsync(string mangaId, CancellationToken cancellationToken = default) =>
            Task.FromResult<MangaDexMangaStatistics?>(null);
        public Task<IReadOnlyList<MangaDexCoverArt>> GetMangaCoversAsync(string mangaId, int limit = 100, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MangaDexCoverArt>>([]);
        public Task<MangaDexManga> GetRandomMangaAsync(IReadOnlyList<string> contentRatings, IReadOnlyList<string>? includedTagIds = null, IReadOnlyList<string>? excludedTagIds = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<MangaDexManga> GetMangaDetailAsync(string mangaId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<MangaDexPagedResult<MangaDexChapter>> GetMangaChaptersAsync(string mangaId, IReadOnlyList<string> languages, IReadOnlyList<string> contentRatings, bool ascending = false, int limit = 100, int offset = 0, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MangaDexPagedResult<MangaDexChapter>([], 0, limit, offset));
        public Task<IReadOnlyList<MangaDexChapter>> GetAllReadableChaptersAsync(string mangaId, IReadOnlyList<string> languages, IReadOnlyList<string> contentRatings, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MangaDexChapter>>([]);
        public Task<MangaDexChapterMetadataResult> GetChapterWithMangaAsync(string chapterId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<MangaDexAtHomeServer> GetAtHomeServerAsync(string chapterId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubMangaDexStorageRepository : IMangaDexStorageRepository
    {
        public Task<IReadOnlyList<MangaDexSavedMangaRecord>> GetSavedMangaAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MangaDexSavedMangaRecord>>([]);
        public Task<MangaDexSavedMangaRecord?> GetSavedMangaByIdAsync(string mangaId, CancellationToken cancellationToken = default) =>
            Task.FromResult<MangaDexSavedMangaRecord?>(null);
        public Task<IReadOnlySet<string>> GetSavedMangaIdsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());
        public Task<bool> IsMangaSavedAsync(string mangaId, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
        public Task SaveMangaAsync(MangaDexSavedMangaRecord record, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task UpdateSavedMangaCheckStateAsync(string mangaId, DateTimeOffset lastCheckedAtUtc, string? latestChapterId, string? latestChapterNumber, string? latestChapterTitle, DateTimeOffset? latestChapterPublishAtUtc, int unreadCount, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task UpdateSavedMangaUnreadCountAsync(string mangaId, int unreadCount, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task SetMangaAutoDownloadAsync(string mangaId, bool enabled, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task UnsaveMangaAsync(string mangaId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task<IReadOnlyDictionary<string, MangaDexReadingProgress>> GetReadingProgressForMangaAsync(string mangaId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, MangaDexReadingProgress>>(new Dictionary<string, MangaDexReadingProgress>());
        public Task<MangaDexReadingProgress?> GetChapterProgressAsync(string mangaId, string chapterId, CancellationToken cancellationToken = default) =>
            Task.FromResult<MangaDexReadingProgress?>(null);
        public Task<MangaDexReadingProgress?> GetLatestReadingProgressAsync(string mangaId, CancellationToken cancellationToken = default) =>
            Task.FromResult<MangaDexReadingProgress?>(null);
        public Task UpsertReadingProgressAsync(MangaDexReadingProgress progress, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task SetChaptersCompletedAsync(string mangaId, IReadOnlyList<(string ChapterId, int TotalPages)> chapters, bool isCompleted, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task<IReadOnlyList<MangaDexUpdateEntry>> GetRecentUpdatesAsync(int limit = 150, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MangaDexUpdateEntry>>([]);
        public Task<IReadOnlySet<string>> GetUpdateChapterIdsForMangaAsync(string mangaId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());
        public Task ReplaceUpdatesForMangaAsync(string mangaId, IReadOnlyList<MangaDexUpdateEntry> entries, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class StubDownloadQueueRepository : IDownloadQueueRepository
    {
        public Task<IReadOnlyList<DownloadJob>> GetAllJobsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<DownloadJob>>([]);
        public Task<DownloadJob?> GetJobByIdAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult<DownloadJob?>(null);
        public Task InsertJobAsync(DownloadJob job, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateJobAsync(DownloadJob job, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateJobPriorityAsync(Guid id, int queuePriority, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> TransitionInterruptedJobsToPausedAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task DeleteJobAsync(Guid id, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> DeleteCompletedJobsAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
    }

    private sealed class StubDownloadPostProcessor : IDownloadPostProcessor
    {
        public Task<string> ProcessAsync(DownloadJob job, DownloadSourceExecutionResult executionResult, DownloadPostProcessOptions options, CancellationToken cancellationToken = default) =>
            Task.FromResult(string.Empty);
    }
}
