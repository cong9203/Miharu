using System.Net;
using System.Text;
using Miharu.Core.Abstractions;
using Miharu.Core.Downloads;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Desktop.ViewModels;
using Miharu.Infrastructure.Archives;
using Miharu.Infrastructure.Downloads;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.Metadata;
using Miharu.Infrastructure.Persistence;
using Miharu.Infrastructure.Scanning;

namespace Miharu.Desktop.Tests;

public sealed class SettingsUpdateAndReleaseNotesTests
{
    [Fact]
    public async ValueTask UpdateStates_ToggleCheckBannerDownloadAndRetryCleanly()
    {
        using var harness = CreateSettingsHarness();
        SettingsViewModel vm = harness.ViewModel;
        StubUpdateService update = harness.UpdateService;

        // Initial idle state
        Assert.True(vm.ShowCheckForUpdatesButton);
        Assert.False(vm.ShowUpdateAvailableBanner);
        Assert.False(vm.ShowDownloadUpdateButton);
        Assert.False(vm.ShowDownloadingUpdateButton);
        Assert.False(vm.ShowInstallUpdateButton);
        Assert.True(vm.IsUpdateButtonIdle);

        // UpToDate
        update.NextCheckResult = new UpdateCheckResult(false, "Up to date", Outcome: UpdateCheckOutcome.UpToDate);
        await vm.CheckForUpdatesCommand.ExecuteAsync(null);
        Assert.True(vm.ShowCheckForUpdatesButton);
        Assert.True(vm.IsUpdateButtonUpToDate);
        Assert.False(vm.ShowUpdateAvailableBanner);

        // Failed
        update.NextCheckResult = new UpdateCheckResult(false, "Network error", Outcome: UpdateCheckOutcome.Failed);
        await vm.CheckForUpdatesCommand.ExecuteAsync(null);
        Assert.True(vm.ShowCheckForUpdatesButton);
        Assert.True(vm.IsUpdateButtonFailed);
        Assert.False(vm.ShowUpdateAvailableBanner);

        // UpdateAvailable
        update.NextCheckResult = new UpdateCheckResult(
            IsUpdateAvailable: true,
            StatusMessage: "Update available: v0.8.0",
            TargetVersion: "v0.8.0",
            Outcome: UpdateCheckOutcome.UpdateAvailable,
            ReleaseNotesMarkdown: "### Added\n- Great feature");
        await vm.CheckForUpdatesCommand.ExecuteAsync(null);
        Assert.False(vm.ShowCheckForUpdatesButton);
        Assert.True(vm.ShowUpdateAvailableBanner);
        Assert.True(vm.ShowDownloadUpdateButton);
        Assert.False(vm.ShowDownloadingUpdateButton);
        Assert.Equal("Update available: v0.8.0", vm.UpdateBannerHeadline);

        // Downloading -> Failure retry restores banner + error message + IsDownloadingUpdate == false
        var downloadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        update.DownloadHandler = async (progress, _) =>
        {
            progress?.Invoke(35);
            await downloadGate.Task.ConfigureAwait(false);
            throw new HttpRequestException("offline");
        };

        Task downloadTask = vm.DownloadUpdateCommand.ExecuteAsync(null);
        Assert.True(vm.IsDownloadingUpdate);
        Assert.False(vm.ShowUpdateAvailableBanner);
        Assert.True(vm.ShowDownloadingUpdateButton);
        Assert.False(vm.ShowDownloadUpdateButton);

        downloadGate.SetResult();
        await downloadTask;

        Assert.False(vm.IsDownloadingUpdate);
        Assert.True(vm.ShowUpdateAvailableBanner);
        Assert.True(vm.ShowDownloadUpdateButton);
        Assert.True(vm.HasUpdateDownloadError);
        Assert.Equal(0, update.ApplyRestartCalls);
    }

    [Fact]
    public async ValueTask DownloadUpdateCommand_ClearsDownloadingFlagBeforeApplyAndRestart()
    {
        using var harness = CreateSettingsHarness();
        SettingsViewModel vm = harness.ViewModel;
        StubUpdateService update = harness.UpdateService;

        bool? wasDownloadingWhenRestartCalled = null;
        update.OnApplyRestart = () => wasDownloadingWhenRestartCalled = vm.IsDownloadingUpdate;
        update.DownloadHandler = (progress, _) =>
        {
            progress?.Invoke(100);
            return Task.CompletedTask;
        };

        vm.ApplyStartupUpdateCheckResult(new UpdateCheckResult(
            IsUpdateAvailable: true,
            StatusMessage: "Update available: v0.8.0",
            TargetVersion: "v0.8.0",
            Outcome: UpdateCheckOutcome.UpdateAvailable));

        await vm.DownloadUpdateCommand.ExecuteAsync(null);

        Assert.Equal(1, update.ApplyRestartCalls);
        Assert.False(wasDownloadingWhenRestartCalled);
        Assert.False(vm.IsDownloadingUpdate);
        Assert.True(vm.ShowInstallUpdateButton); // Safety fallback if ApplyUpdatesAndRestart returned
    }

    [Fact]
    public async ValueTask ReleaseNotesViewer_LoadsEmbeddedTwoReleasesAndPendingUpdateNotesWithFallback()
    {
        using var harness = CreateSettingsHarness();
        SettingsViewModel vm = harness.ViewModel;
        StubUpdateService update = harness.UpdateService;

        // Open Licenses first to verify mutual exclusivity
        vm.OpenLicensesDialogCommand.Execute(null);
        Assert.True(vm.IsLicensesDialogOpen);

        vm.OpenReleaseNotesCommand.Execute(null);
        Assert.False(vm.IsLicensesDialogOpen);
        Assert.True(vm.IsReleaseNotesDialogOpen);
        Assert.False(vm.IsLoadingReleaseNotes);
        Assert.InRange(vm.DisplayedChangelogReleases.Count, 1, 2);
        Assert.Equal("0.7.0", vm.DisplayedChangelogReleases[0].Version);
        if (vm.DisplayedChangelogReleases.Count == 2)
        {
            Assert.Equal("0.6.5", vm.DisplayedChangelogReleases[1].Version);
        }

        // Pending update with remote fetch fallback
        update.RemoteNotesToReturn = "### Added\n- Remote note item";
        vm.ApplyStartupUpdateCheckResult(new UpdateCheckResult(
            IsUpdateAvailable: true,
            StatusMessage: "Update available: v0.8.0",
            TargetVersion: "v0.8.0",
            Outcome: UpdateCheckOutcome.UpdateAvailable,
            ReleaseNotesMarkdown: null));

        await vm.ViewPendingUpdateChangelogCommand.ExecuteAsync(null);
        Assert.True(vm.IsReleaseNotesDialogOpen);
        Assert.False(vm.IsLoadingReleaseNotes);
        Assert.Single(vm.DisplayedChangelogReleases);
        Assert.Equal("Remote note item", vm.DisplayedChangelogReleases[0].Sections[0].Items[0]);
        Assert.Equal(1, update.FetchNotesCalls);

        // Cached notes skip second remote fetch
        await vm.ViewPendingUpdateChangelogCommand.ExecuteAsync(null);
        Assert.Equal(1, update.FetchNotesCalls);

        // Offline / missing notes show fallback
        update.RemoteNotesToReturn = null;
        vm.ApplyStartupUpdateCheckResult(new UpdateCheckResult(
            IsUpdateAvailable: true,
            StatusMessage: "Update available: v0.9.0",
            TargetVersion: "v0.9.0",
            Outcome: UpdateCheckOutcome.UpdateAvailable,
            ReleaseNotesMarkdown: null));

        await vm.ViewPendingUpdateChangelogCommand.ExecuteAsync(null);
        Assert.Empty(vm.DisplayedChangelogReleases);
        Assert.True(vm.ShowReleaseNotesFallback);
    }

    [Fact]
    public void TryValidateSemVerTag_AcceptsValidSemVerAndRejectsUnsafeInputs()
    {
        Assert.True(AppUpdateService.TryValidateSemVerTag("0.7.0", out string clean1));
        Assert.Equal("0.7.0", clean1);

        Assert.True(AppUpdateService.TryValidateSemVerTag("v0.7.0-beta.1+build.4", out string clean2));
        Assert.Equal("0.7.0-beta.1", clean2);

        Assert.False(AppUpdateService.TryValidateSemVerTag(null, out _));
        Assert.False(AppUpdateService.TryValidateSemVerTag("", out _));
        Assert.False(AppUpdateService.TryValidateSemVerTag("../0.7.0", out _));
        Assert.False(AppUpdateService.TryValidateSemVerTag("0.7.0?foo=bar", out _));
        Assert.False(AppUpdateService.TryValidateSemVerTag("latest", out _));
    }

    [Fact]
    public async ValueTask FetchReleaseNotesMarkdownAsync_ParsesBodyAndRejectsOversizedPayload()
    {
        using var okClient = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"body":"### Added\n- Hello"}""", Encoding.UTF8, "application/json")
            }));
        var okService = new AppUpdateService(okClient);
        string? body = await okService.FetchReleaseNotesMarkdownAsync("v0.7.0", TestContext.Current.CancellationToken);
        Assert.Equal("### Added\n- Hello", body);

        using var bigClient = new HttpClient(new StubHttpMessageHandler(_ =>
        {
            string huge = new('a', AppUpdateService.MaxReleaseNotesResponseBytes + 1024);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($"{{\"body\":\"{huge}\"}}", Encoding.UTF8, "application/json")
            };
        }));
        var bigService = new AppUpdateService(bigClient);
        string? rejected = await bigService.FetchReleaseNotesMarkdownAsync("v0.7.0", TestContext.Current.CancellationToken);
        Assert.Null(rejected);
    }

    private static SettingsHarness CreateSettingsHarness()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"miharu-settings-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        var dbProvider = DefaultDatabasePathProvider.ForPath(Path.Combine(tempDir, "miharu.db"));
        var cacheProvider = DefaultCachePathProvider.ForDirectory(Path.Combine(tempDir, "covers"));
        var connectionFactory = new SqliteConnectionFactory(dbProvider, pooling: false);
        var dbInitializer = new SqliteDatabaseInitializer(connectionFactory);
        var libraryRepo = new SqliteLibraryRepository(connectionFactory);
        var archiveReader = new LocalArchiveReader();
        var metadataParser = new ComicInfoXmlParser();
        var scanner = new LocalLibraryScanner(libraryRepo, archiveReader, metadataParser);
        var decoder = new SkiaPageDecoder();
        var colorExtractor = new SkiaDominantColorExtractor(decoder);
        var source = new LocalMangaSource(archiveReader);
        var coverPipeline = new SkiaCoverPipeline(cacheProvider, source, decoder, colorExtractor);
        var coverSync = new CoverSyncService(libraryRepo, coverPipeline);
        var backupService = new SqliteDatabaseBackupService(connectionFactory, dbInitializer);
        var orchestrator = new LibraryOrchestrator(libraryRepo, scanner, coverSync, backupService);
        var settingsService = new AppSettingsService(dbProvider);
        var themeService = new ThemeService();
        var coverLoader = new AsyncCoverImageLoader();
        var updateService = new StubUpdateService();
        var defaultRule = new DownloadSourceRule(DownloadOutputFormat.NoCompression, string.Empty);
        var downloadQueue = new DownloadQueueService(
            new StubDownloadQueueRepository(),
            [],
            new StubDownloadPostProcessor(),
            () => new DownloadRuntimeSettings(tempDir, DownloadFileNamingFormat.Original, false, 1, defaultRule, defaultRule, defaultRule, defaultRule),
            stagingRootDirectory: Path.Combine(tempDir, "staging"));

        var vm = new SettingsViewModel(
            settingsService,
            themeService,
            dbProvider,
            cacheProvider,
            orchestrator,
            coverLoader,
            new StubFolderPickerService(),
            updateService,
            new StubPixivAuthService(),
            new PixivDataSyncBus(),
            new StubGalleryDlToolManager(),
            downloadQueue,
            new StubFileAssociationService());

        return new SettingsHarness(tempDir, vm, updateService, settingsService, downloadQueue, coverLoader);
    }

    private sealed class SettingsHarness : IDisposable
    {
        private readonly string _tempDir;
        private readonly AppSettingsService _settingsService;
        private readonly DownloadQueueService _downloadQueue;
        private readonly AsyncCoverImageLoader _coverLoader;

        public SettingsHarness(
            string tempDir,
            SettingsViewModel viewModel,
            StubUpdateService updateService,
            AppSettingsService settingsService,
            DownloadQueueService downloadQueue,
            AsyncCoverImageLoader coverLoader)
        {
            _tempDir = tempDir;
            ViewModel = viewModel;
            UpdateService = updateService;
            _settingsService = settingsService;
            _downloadQueue = downloadQueue;
            _coverLoader = coverLoader;
        }

        public SettingsViewModel ViewModel { get; }
        public StubUpdateService UpdateService { get; }

        public void Dispose()
        {
            ViewModel.Dispose();
            _downloadQueue.Dispose();
            _settingsService.Dispose();
            _coverLoader.Dispose();
            try
            {
                if (Directory.Exists(_tempDir))
                {
                    Directory.Delete(_tempDir, recursive: true);
                }
            }
            catch
            {
                // Ignore temp cleanup races on Windows.
            }
        }
    }

    private sealed class StubUpdateService : IAppUpdateService
    {
        public string CurrentVersionLabel => "0.7.0";
        public bool IsInstalled => true;
        public bool HasPendingUpdate { get; private set; }
        public bool IsUpdateDownloaded { get; private set; }
        public UpdateCheckResult NextCheckResult { get; set; } = new(false, "Up to date", Outcome: UpdateCheckOutcome.UpToDate);
        public Func<Action<int>?, CancellationToken, Task>? DownloadHandler { get; set; }
        public Action? OnApplyRestart { get; set; }
        public int ApplyRestartCalls { get; private set; }
        public int FetchNotesCalls { get; private set; }
        public string? RemoteNotesToReturn { get; set; }

        public Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
        {
            HasPendingUpdate = NextCheckResult.IsUpdateAvailable;
            IsUpdateDownloaded = false;
            return Task.FromResult(NextCheckResult);
        }

        public async Task DownloadUpdateAsync(Action<int>? progress = null, CancellationToken cancellationToken = default)
        {
            if (DownloadHandler is not null)
            {
                await DownloadHandler(progress, cancellationToken).ConfigureAwait(false);
            }

            IsUpdateDownloaded = true;
        }

        public void ApplyDownloadedUpdateAndRestart()
        {
            ApplyRestartCalls++;
            OnApplyRestart?.Invoke();
        }

        public Task<string?> FetchReleaseNotesMarkdownAsync(string targetVersion, CancellationToken cancellationToken = default)
        {
            FetchNotesCalls++;
            return Task.FromResult(RemoteNotesToReturn);
        }
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }

    private sealed class StubFolderPickerService : IFolderPickerService
    {
        public Task<string?> PickFolderAsync(string title, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveFileAsync(string title, string suggestedFileName, string defaultExtension, string filterName, IReadOnlyList<string> patterns, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickOpenFileAsync(string title, string filterName, IReadOnlyList<string> patterns, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class StubPixivAuthService : IPixivAuthService
    {
        public bool HasRefreshToken => false;
        public string? CurrentUserName => null;
        public void ConfigureRefreshToken(string? refreshToken) { }
        public Task<PixivAuthValidationResult> ValidateRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PixivAuthValidationResult(false, null, null, null, null));
        public Task<string> GetValidAccessTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult(string.Empty);
        public void InvalidateAccessToken() { }
    }

    private sealed class StubGalleryDlToolManager : IGalleryDlToolManager
    {
        public string ExecutablePath => string.Empty;
        public bool IsInstalled => false;
        public GalleryDlToolStatus GetQuickInstalledStatus() => new(GalleryDlInstallState.NotInstalled, null, null, null, "Not installed");
        public Task<GalleryDlToolStatus> GetInstalledStatusAsync(CancellationToken cancellationToken = default) => Task.FromResult(GetQuickInstalledStatus());
        public Task<GalleryDlToolStatus> CheckLatestReleaseAsync(CancellationToken cancellationToken = default) => Task.FromResult(GetQuickInstalledStatus());
        public Task<GalleryDlToolStatus> DownloadOrUpdateAsync(IProgress<double>? progress = null, Func<bool>? hasActiveGalleryDlJobs = null, CancellationToken cancellationToken = default) => Task.FromResult(GetQuickInstalledStatus());
    }

    private sealed class StubFileAssociationService : IFileAssociationService
    {
        public bool IsSupported => false;
        public FileAssociationStatus GetStatus() => new(false, false, null, "Unsupported");
        public FileAssociationResult RegisterCurrentUserAssociations(string executablePath) => new(false, "Unsupported", GetStatus());
        public FileAssociationResult UnregisterCurrentUserAssociations() => new(false, "Unsupported", GetStatus());
        public FileAssociationResult OpenDefaultAppsSettings() => new(false, "Unsupported", GetStatus());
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
