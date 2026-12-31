using Miharu.Core.Abstractions;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.ViewModels;
using Miharu.Infrastructure.Archives;
using Miharu.Infrastructure.Downloads;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.MangaDex;
using Miharu.Infrastructure.Metadata;
using Miharu.Infrastructure.Persistence;
using Miharu.Infrastructure.Pixiv;
using Miharu.Infrastructure.Platform;
using Miharu.Infrastructure.Scanning;

namespace Miharu.Desktop.Services;

/// <summary>
/// Lightweight, compile-time-safe Composition Root wiring <c>Miharu.Core</c>,
/// <c>Miharu.Infrastructure</c>, <c>ThemeService</c>, <c>AppSettingsService</c>,
/// and Desktop Shell ViewModels.
/// </summary>
public sealed class AppServices : IDisposable
{
    private readonly Lock _autoRescanLock = new();
    private readonly List<string> _pendingAutoRescanPaths = [];
    private CancellationTokenSource? _autoRescanDebounceCts;
    private bool _disposed;

    public AppServices()
    {
        DatabasePathProvider = DefaultDatabasePathProvider.Create();
        CachePathProvider = DefaultCachePathProvider.Create();
        ConnectionFactory = new SqliteConnectionFactory(DatabasePathProvider);
        DatabaseInitializer = new SqliteDatabaseInitializer(ConnectionFactory);
        DatabaseBackupService = new SqliteDatabaseBackupService(ConnectionFactory, DatabaseInitializer);
        LibraryRepository = new SqliteLibraryRepository(ConnectionFactory);
        ReaderSettingsRepository = new SqliteReaderSettingsRepository(ConnectionFactory);

        SettingsService = new AppSettingsService(DatabasePathProvider);

        ArchiveReader = new LocalArchiveReader();
        MetadataParser = new ComicInfoXmlParser();
        ComicInfoWriter = new ComicInfoXmlWriter(static (ctx, ex) => CrashLogger.LogException(ctx, ex));
        FolderWatcher = new LibraryFolderWatcherService(logError: static (ctx, ex) => CrashLogger.LogException(ctx, ex));
        MangaSource = new LocalMangaSource(ArchiveReader, () => SettingsService.Current.ReaderRamCacheLimitMb);
        LibraryScanner = new LocalLibraryScanner(LibraryRepository, ArchiveReader, MetadataParser);

        PageDecoder = new SkiaPageDecoder();
        DominantColorExtractor = new SkiaDominantColorExtractor(PageDecoder);
        CoverCacheService = new SkiaCoverPipeline(CachePathProvider, MangaSource, PageDecoder, DominantColorExtractor);
        CoverSyncService = new CoverSyncService(LibraryRepository, CoverCacheService);

        ThemeService = new ThemeService();
        AppSettings initialSettings = SettingsService.Current;
        ThemeService.ApplyAppearance(
            initialSettings.ThemeMode,
            initialSettings.AccentHex,
            initialSettings.IsAdaptiveCoverTintEnabled,
            initialSettings.IsGlassTransparencyEnabled,
            initialSettings.IsAmbientTintEnabled);

        FolderPickerService = new AvaloniaFolderPickerService();
        FileAssociationService = new WindowsFileAssociationService();
        CoverImageLoader = new AsyncCoverImageLoader();
        UpdateService = new AppUpdateService();
        LibraryOrchestrator = new LibraryOrchestrator(
            LibraryRepository,
            LibraryScanner,
            CoverSyncService,
            DatabaseBackupService,
            ComicInfoWriter,
            FolderWatcher);
        FolderWatcher.IsEnabled = initialSettings.AutoWatchLibraryFolders;
        FolderWatcher.FoldersChanged += OnLibraryFoldersChanged;

        // Strictly decoupled Online Pixiv subsystem (separate SQLite tables, HTTP clients, and in-memory image cache)
        PixivStorageRepository = new SqlitePixivStorageRepository(ConnectionFactory);
        PixivDataSyncBus = new PixivDataSyncBus();
        PixivAuthService = new PixivAuthService(
            onRefreshTokenRotated: rotatedToken => SettingsService.Update(s => s with { PixivRefreshToken = rotatedToken }));
        PixivAuthService.ConfigureRefreshToken(initialSettings.PixivRefreshToken);
        PixivApiClient = new PixivApiClient(PixivAuthService);
        PixivImageClient = new PixivImageClient();
        PixivRemoteImageLoader = new PixivRemoteImageLoader(PixivImageClient, DominantColorExtractor);

        // Strictly decoupled Online MangaDex subsystem (rate-limited REST v5 + MangaDex@Home streaming + offline-first SQLite)
        MangaDexStorageRepository = new SqliteMangaDexStorageRepository(ConnectionFactory);
        MangaDexDataSyncBus = new MangaDexDataSyncBus();
        MangaDexApiClient = new MangaDexApiClient();
        MangaDexImageClient = new MangaDexImageClient();
        MangaDexRemoteImageLoader = new MangaDexRemoteImageLoader(MangaDexImageClient, DominantColorExtractor);

        // Hybrid Downloader subsystem (native C# Pixiv + MangaDex + gallery-dl.exe sidecar)
        DownloadQueueRepository = new SqliteDownloadQueueRepository(ConnectionFactory);
        DownloadThumbnailHelper = new DownloadThumbnailHelper(pageDecoder: PageDecoder);
        GalleryDlToolManager = new GalleryDlToolManager();
        DownloadPostProcessor = new DownloadPostProcessor();

        IDownloadSourceHandler[] downloadHandlers =
        [
            new PixivDownloadHandler(PixivAuthService, PixivApiClient, PixivImageClient, DownloadThumbnailHelper),
            new GalleryDlDownloadHandler(GalleryDlToolManager, DownloadThumbnailHelper),
            new MangaDexDownloadHandler(
                MangaDexApiClient,
                MangaDexImageClient,
                DownloadThumbnailHelper,
                () => SettingsService.Current.MangaDexReadingQuality)
        ];

        DownloadQueueService = new DownloadQueueService(
            DownloadQueueRepository,
            downloadHandlers,
            DownloadPostProcessor,
            () => SettingsService.Current.ToDownloadRuntimeSettings());

        PixivDownloadBridge = new PixivDownloadBridge(DownloadQueueService);
        PixivDataSyncBus.AttachDownloadBridge(PixivDownloadBridge);
        MangaDexDownloadBridge = new MangaDexDownloadBridge(DownloadQueueService);
        ToastService = new AppToastService(DownloadQueueService);

        SettingsService.SettingsChanged += OnSettingsChangedForDownloader;
        DownloadQueueService.JobCompleted += OnDownloadJobCompleted;

        SettingsViewModel = new SettingsViewModel(
            SettingsService,
            ThemeService,
            DatabasePathProvider,
            CachePathProvider,
            LibraryOrchestrator,
            CoverImageLoader,
            FolderPickerService,
            UpdateService,
            PixivAuthService,
            PixivDataSyncBus,
            GalleryDlToolManager,
            DownloadQueueService,
            FileAssociationService);

        MainWindowViewModel = new MainWindowViewModel(
            SettingsService,
            ThemeService,
            LibraryOrchestrator,
            FolderPickerService,
            CoverImageLoader,
            MangaSource,
            PageDecoder,
            UpdateService,
            SettingsViewModel,
            ReaderSettingsRepository,
            PixivStorageRepository,
            PixivAuthService,
            PixivApiClient,
            PixivImageClient,
            PixivRemoteImageLoader,
            PixivDataSyncBus,
            DownloadQueueService,
            GalleryDlToolManager,
            PixivDownloadBridge,
            MangaDexApiClient,
            MangaDexImageClient,
            MangaDexRemoteImageLoader,
            MangaDexDownloadBridge,
            MangaDexStorageRepository,
            MangaDexDataSyncBus,
            ToastService);
    }

    public DefaultDatabasePathProvider DatabasePathProvider { get; }
    public DefaultCachePathProvider CachePathProvider { get; }
    public SqliteConnectionFactory ConnectionFactory { get; }
    public SqliteDatabaseInitializer DatabaseInitializer { get; }
    public SqliteDatabaseBackupService DatabaseBackupService { get; }
    public ILibraryRepository LibraryRepository { get; }
    public IReaderSettingsRepository ReaderSettingsRepository { get; }

    public LocalArchiveReader ArchiveReader { get; }
    public IMetadataParser MetadataParser { get; }
    public IComicInfoWriter ComicInfoWriter { get; }
    public ILibraryFolderWatcher FolderWatcher { get; }
    public IMangaSource MangaSource { get; }
    public ILibraryScanner LibraryScanner { get; }

    public SkiaPageDecoder PageDecoder { get; }
    public SkiaDominantColorExtractor DominantColorExtractor { get; }
    public ICoverCacheService CoverCacheService { get; }
    public CoverSyncService CoverSyncService { get; }

    public AppSettingsService SettingsService { get; }
    public ThemeService ThemeService { get; }
    public AvaloniaFolderPickerService FolderPickerService { get; }
    public IFileAssociationService FileAssociationService { get; }
    public AsyncCoverImageLoader CoverImageLoader { get; }
    public AppUpdateService UpdateService { get; }
    public LibraryOrchestrator LibraryOrchestrator { get; }
    public IPixivStorageRepository PixivStorageRepository { get; }
    public PixivDataSyncBus PixivDataSyncBus { get; }
    public PixivAuthService PixivAuthService { get; }
    public PixivApiClient PixivApiClient { get; }
    public PixivImageClient PixivImageClient { get; }
    public PixivRemoteImageLoader PixivRemoteImageLoader { get; }
    public MangaDexApiClient MangaDexApiClient { get; }
    public MangaDexImageClient MangaDexImageClient { get; }
    public MangaDexRemoteImageLoader MangaDexRemoteImageLoader { get; }
    public IMangaDexStorageRepository MangaDexStorageRepository { get; }
    public MangaDexDataSyncBus MangaDexDataSyncBus { get; }
    public IDownloadQueueRepository DownloadQueueRepository { get; }
    public DownloadThumbnailHelper DownloadThumbnailHelper { get; }
    public GalleryDlToolManager GalleryDlToolManager { get; }
    public IDownloadPostProcessor DownloadPostProcessor { get; }
    public DownloadQueueService DownloadQueueService { get; }
    public PixivDownloadBridge PixivDownloadBridge { get; }
    public MangaDexDownloadBridge MangaDexDownloadBridge { get; }
    public AppToastService ToastService { get; }
    public SettingsViewModel SettingsViewModel { get; }
    public MainWindowViewModel MainWindowViewModel { get; }

    /// <summary>
    /// Initializes SQLite WAL mode and schema migrations strictly off the UI thread.
    /// </summary>
    public Task InitializeAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => DatabaseInitializer.InitializeAsync(cancellationToken), cancellationToken);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SettingsService.SettingsChanged -= OnSettingsChangedForDownloader;
        DownloadQueueService.JobCompleted -= OnDownloadJobCompleted;
        FolderWatcher.FoldersChanged -= OnLibraryFoldersChanged;

        CancellationTokenSource? debounceCts;
        lock (_autoRescanLock)
        {
            debounceCts = _autoRescanDebounceCts;
            _autoRescanDebounceCts = null;
            _pendingAutoRescanPaths.Clear();
        }

        debounceCts?.Cancel();
        debounceCts?.Dispose();

        DownloadQueueService.Dispose();
        ToastService.Dispose();
        PixivDownloadBridge.Dispose();
        MangaDexDownloadBridge.Dispose();
        GalleryDlToolManager.Dispose();

        MainWindowViewModel.Dispose();
        SettingsViewModel.Dispose();
        LibraryOrchestrator.Dispose();
        FolderWatcher.Dispose();
        MangaDexRemoteImageLoader.Dispose();
        MangaDexImageClient.Dispose();
        MangaDexApiClient.Dispose();
        PixivRemoteImageLoader.Dispose();
        PixivImageClient.Dispose();
        PixivApiClient.Dispose();
        PixivAuthService.Dispose();
        CoverImageLoader.Dispose();
        SettingsService.Dispose();
    }

    private void OnSettingsChangedForDownloader(object? sender, AppSettings settings)
    {
        if (!_disposed)
        {
            FolderWatcher.IsEnabled = settings.AutoWatchLibraryFolders;
            DownloadQueueService.NotifySettingsChanged();
        }
    }

    private void OnLibraryFoldersChanged(object? sender, LibraryFoldersChangedEventArgs e)
    {
        if (!_disposed && e.RootIds.Count > 0)
        {
            _ = RescanRootsObservedAsync(e.RootIds);
        }
    }

    private async Task RescanRootsObservedAsync(IReadOnlyList<Guid> rootIds)
    {
        try
        {
            await LibraryOrchestrator.RescanRootsAsync(rootIds).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Ignore shutdown cancellations.
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("AppServices.OnLibraryFoldersChanged", ex);
        }
    }

    private void OnDownloadJobCompleted(object? sender, DownloadJob completedJob)
    {
        if (_disposed || string.IsNullOrWhiteSpace(completedJob.OutputPath))
        {
            return;
        }

        CancellationTokenSource nextCts;
        CancellationTokenSource? prevCts;

        lock (_autoRescanLock)
        {
            if (_disposed)
            {
                return;
            }

            _pendingAutoRescanPaths.Add(completedJob.OutputPath);
            prevCts = _autoRescanDebounceCts;
            nextCts = new CancellationTokenSource();
            _autoRescanDebounceCts = nextCts;
        }

        prevCts?.Cancel();
        prevCts?.Dispose();

        _ = RunDebouncedAutoRescanAsync(nextCts.Token);
    }

    private async Task RunDebouncedAutoRescanAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(1500), cancellationToken).ConfigureAwait(false);

            List<string> completedPaths;
            lock (_autoRescanLock)
            {
                completedPaths = [.. _pendingAutoRescanPaths];
                _pendingAutoRescanPaths.Clear();
            }

            if (completedPaths.Count == 0 || _disposed)
            {
                return;
            }

            IReadOnlyList<LibraryRoot> roots = await LibraryRepository.GetLibraryRootsAsync(cancellationToken).ConfigureAwait(false);
            if (roots.Count == 0 || _disposed)
            {
                return;
            }

            string[] rootPaths = roots.Select(static r => r.Path).ToArray();
            bool anyInsideLibrary = completedPaths.Any(path => DownloadPathTemplateResolver.IsPathInsideAnyLibraryRoot(path, rootPaths));

            if (anyInsideLibrary && !_disposed)
            {
                using var _ = FolderWatcher.SuppressPath(
                    SettingsService.Current.DownloadDirectory,
                    TimeSpan.FromMilliseconds(2500));
                await LibraryOrchestrator.RescanAllAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Debounced by a newer completion or shutdown.
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("AppServices.RunDebouncedAutoRescanAsync", ex);
        }
    }
}
