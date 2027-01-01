using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Desktop.ViewModels;
using Miharu.Infrastructure.Pixiv;

namespace Miharu.Desktop.Tests;

public sealed class PixivBrowseViewModelBaseTests
{
    private static PixivArtwork CreateSampleArtwork(long id, string title, string artist, string tag) =>
        new(
            Id: id,
            Title: title,
            Caption: string.Empty,
            Artist: new PixivArtistSummary(100 + id, artist, $"user_{id}", null),
            ThumbnailUrl: "https://example.invalid/thumb.jpg",
            Pages: [new PixivPageImageUrls("https://example.invalid/sq.jpg", "https://example.invalid/med.jpg", "https://example.invalid/lg.jpg", "https://example.invalid/orig.jpg")],
            Tags: [new PixivTag(tag, null)],
            PageCount: 1,
            Width: 800,
            Height: 1200,
            TotalView: 100,
            TotalBookmarks: 10,
            XRestrict: 0,
            CreatedAtUtc: DateTimeOffset.UtcNow);

    [Fact]
    public async ValueTask SharedBase_SaveFilterSortViewModeAndDispose_WorkAcrossConcreteViewModels()
    {
        var api = new StubApiClient();
        var auth = new StubAuthService();
        var storage = new RecordingStorageRepository();
        using var loader = new PixivRemoteImageLoader(new StubImageClient(), new StubColorExtractor());
        var theme = new ThemeService();
        var sync = new PixivDataSyncBus();

        int syncNotifications = 0;
        sync.SavedArtworksChanged += (_, _) => syncNotifications++;

        var artworkA = CreateSampleArtwork(1, "Alpha", "ArtistOne", "fantasy");
        var artworkB = CreateSampleArtwork(2, "Beta", "ArtistTwo", "scifi");
        api.Artworks = [artworkA, artworkB];

        var rankings = new PixivRankingsViewModel(
            api, auth, storage, loader, theme, sync,
            static (_, _) => { }, static (_, _) => { }, static () => { });
        var following = new PixivFollowingViewModel(
            api, auth, storage, loader, theme, sync,
            static (_, _) => { }, static (_, _) => { }, static () => { });
        var favTags = new PixivFavoriteTagsViewModel(
            storage, api, auth, loader, theme, sync,
            static (_, _) => { }, static (_, _) => { }, static () => { });
        var saved = new PixivSavedViewModel(
            storage, api, auth, loader, theme, sync,
            static (_, _) => { }, static (_, _) => { }, static (_, _) => { }, static () => { });
        var search = new PixivSearchViewModel(
            api, auth, storage, loader, theme, sync,
            static (_, _) => { }, static (_, _) => { }, static (_, _) => { }, static () => { });

        // All 5 derive from PixivBrowseViewModelBase.
        PixivBrowseViewModelBase[] all = [rankings, following, favTags, saved, search];
        Assert.All(all, static vm => Assert.IsAssignableFrom<PixivBrowseViewModelBase>(vm));

        // Verify shared Refresh + Filter + Sort + ViewMode + Save toggle on Following.
        await following.RefreshAsync();
        Assert.Equal(2, following.Artworks.Count);
        Assert.Equal(["ArtistOne", "ArtistTwo"], following.GetFilterAuthorOptions());
        Assert.Equal(["fantasy", "scifi"], following.GetFilterTagOptions());

        following.SetViewMode(BrowseViewMode.Small);
        Assert.True(following.IsSmallView);
        Assert.All(following.Artworks, static c => Assert.True(c.IsSmallView));

        following.ApplyToolbarFilter(new PixivFilterCriteria(Author: "ArtistTwo"));
        Assert.Single(following.Artworks);
        Assert.Equal(2, following.Artworks[0].ArtworkId);

        following.ResetToolbarFilter();
        Assert.Equal(2, following.Artworks.Count);

        following.SetSort(PixivSortField.Title, SortDirection.Descending);
        Assert.Equal("Beta", following.Artworks[0].Title);

        // Save toggle persists via storage and notifies PixivDataSyncBus.
        following.Artworks[0].ToggleSaveCommand.Execute(null);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Contains(2L, storage.SavedIds);
        Assert.True(syncNotifications >= 1);

        // Dispose all 5 and verify bus/theme notifications post-disposal never throw.
        foreach (PixivBrowseViewModelBase vm in all)
        {
            vm.Dispose();
        }

        sync.NotifySavedArtworksChanged();
        sync.NotifySavedArtistsChanged();
        sync.NotifyFavoriteTagsChanged();
        sync.NotifyAuthStateChanged();
        theme.SetGlassTransparencyEnabled(false);
    }

    [Fact]
    public void ResetLoadCts_ReturnsValidTokenAndIsSafeDuringAndAfterDispose()
    {
        var api = new StubApiClient();
        var auth = new StubAuthService();
        var storage = new RecordingStorageRepository();
        using var loader = new PixivRemoteImageLoader(new StubImageClient(), new StubColorExtractor());
        var theme = new ThemeService();
        var sync = new PixivDataSyncBus();

        var vm = new TestPixivBrowseViewModel(api, auth, storage, loader, theme, sync);

        CancellationToken firstToken = vm.InvokeResetLoadCts();
        Assert.False(firstToken.IsCancellationRequested);

        CancellationToken secondToken = vm.InvokeResetLoadCts();
        Assert.True(firstToken.IsCancellationRequested);
        Assert.False(secondToken.IsCancellationRequested);

        vm.Dispose();
        Assert.True(secondToken.IsCancellationRequested);

        // Post-disposal call must return an already-canceled token without throwing or leaking a CTS.
        CancellationToken afterDisposeToken = vm.InvokeResetLoadCts();
        Assert.True(afterDisposeToken.IsCancellationRequested);
    }

    private sealed class TestPixivBrowseViewModel(
        IPixivApiClient apiClient,
        IPixivAuthService authService,
        IPixivStorageRepository storage,
        PixivRemoteImageLoader imageLoader,
        ThemeService themeService,
        PixivDataSyncBus syncBus)
        : PixivBrowseViewModelBase(
            "Test",
            "Test",
            apiClient,
            authService,
            storage,
            imageLoader,
            themeService,
            syncBus,
            static (_, _) => { },
            static (_, _) => { },
            static () => { })
    {
        public CancellationToken InvokeResetLoadCts() => ResetLoadCts();
        protected override IEnumerable<PixivArtworkCardViewModel> EnumerateAllRawArtworks() => [];
        protected override IReadOnlyList<PixivArtworkCardViewModel> GetFilterSourceArtworks() => [];
        protected override void OnToolbarProjectionChanged() { }
        protected override void NotifyVisibilityProperties() { }
    }

    private sealed class StubColorExtractor : IDominantColorExtractor
    {
        public string ExtractDominantColorHex(Stream imageStream) => "#3B82F6";
    }

    private sealed class StubAuthService : IPixivAuthService
    {
        public bool HasRefreshToken => true;
        public string? CurrentUserName => "Tester";
        public void ConfigureRefreshToken(string? refreshToken) { }
        public Task<PixivAuthValidationResult> ValidateRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PixivAuthValidationResult(true, "Tester", 1, null, null));
        public Task<string> GetValidAccessTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult("token");
        public void InvalidateAccessToken() { }
    }

    private sealed class StubImageClient : IPixivImageClient
    {
        public Task<Stream> OpenImageStreamAsync(string imageUrl, CancellationToken cancellationToken = default) => Task.FromResult<Stream>(new MemoryStream());
        public Task<long> DownloadImageToFileAsync(string imageUrl, string destinationPath, Action<long>? onBytesReceived = null, CancellationToken cancellationToken = default) => Task.FromResult(0L);
    }

    private sealed class StubApiClient : IPixivApiClient
    {
        public IReadOnlyList<PixivArtwork> Artworks { get; set; } = [];
        public Task<PixivArtworkPageResult> GetRecommendedArtworksAsync(PixivAgeFilter? ageFilter = null, string? nextUrl = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PixivArtworkPageResult(Artworks, null));
        public Task<PixivArtworkPageResult> GetFollowingArtworksAsync(string? nextUrl = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PixivArtworkPageResult(Artworks, null));
        public Task<PixivArtworkPageResult> GetRankingsAsync(PixivAgeFilter ageFilter, PixivRankingPeriod period, string? nextUrl = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PixivArtworkPageResult(Artworks, null));
        public Task<PixivArtworkPageResult> SearchArtworksAsync(string query, PixivSearchScope scope, PixivAgeFilter? ageFilter = null, string? nextUrl = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PixivArtworkPageResult(Artworks, null));
        public Task<PixivArtistSearchResult> SearchArtistsAsync(string query, string? nextUrl = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PixivArtistSearchResult([], [], null));
        public Task<PixivArtwork> GetArtworkDetailAsync(long artworkId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PixivArtworkPageResult> GetRelatedArtworksAsync(long artworkId, string? nextUrl = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PixivArtworkPageResult([], null));
        public Task<PixivArtistProfile> GetArtistProfileAsync(long artistId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PixivArtworkPageResult> GetArtistArtworksAsync(long artistId, string? nextUrl = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PixivArtworkPageResult(Artworks, null));
        public Task<PixivTagInfo> GetTagInfoAsync(string tagName, PixivAgeFilter? ageFilter = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PixivTagInfo(tagName, null, null, null, null));
    }

    private sealed class RecordingStorageRepository : IPixivStorageRepository
    {
        public HashSet<long> SavedIds { get; } = [];
        public Task<IReadOnlyList<PixivSavedArtworkRecord>> GetSavedArtworksAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PixivSavedArtworkRecord>>([]);
        public Task<IReadOnlySet<long>> GetSavedArtworkIdsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<long>>(new HashSet<long>(SavedIds));
        public Task<bool> IsArtworkSavedAsync(long artworkId, CancellationToken cancellationToken = default) =>
            Task.FromResult(SavedIds.Contains(artworkId));
        public Task SaveArtworkAsync(PixivSavedArtworkRecord record, CancellationToken cancellationToken = default)
        {
            SavedIds.Add(record.ArtworkId);
            return Task.CompletedTask;
        }
        public Task RemoveSavedArtworkAsync(long artworkId, CancellationToken cancellationToken = default)
        {
            SavedIds.Remove(artworkId);
            return Task.CompletedTask;
        }
        public Task<IReadOnlyList<PixivSavedArtistRecord>> GetSavedArtistsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PixivSavedArtistRecord>>([]);
        public Task<IReadOnlySet<long>> GetSavedArtistIdsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<long>>(new HashSet<long>());
        public Task<bool> IsArtistSavedAsync(long artistId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task SaveArtistAsync(PixivSavedArtistRecord record, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RemoveSavedArtistAsync(long artistId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<PixivFavoriteTagRecord>> GetFavoriteTagsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PixivFavoriteTagRecord>>([]);
        public Task<IReadOnlySet<string>> GetFavoriteTagNamesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());
        public Task<bool> IsTagFavoritedAsync(string tagName, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddFavoriteTagAsync(PixivFavoriteTagRecord record, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RemoveFavoriteTagAsync(string tagName, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
