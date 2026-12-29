using Miharu.Core.Abstractions;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.ViewModels;
using Miharu.Infrastructure.Archives;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.Metadata;
using Miharu.Infrastructure.Persistence;
using Miharu.Infrastructure.Pixiv;
using Miharu.Infrastructure.Scanning;

namespace Miharu.Desktop.Services;

/// <summary>
/// Lightweight, compile-time-safe Composition Root wiring <c>Miharu.Core</c>,
/// <c>Miharu.Infrastructure</c>, <c>ThemeService</c>, <c>AppSettingsService</c>,
/// and Desktop Shell ViewModels.
/// </summary>
public sealed class AppServices : IDisposable
{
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
        CoverImageLoader = new AsyncCoverImageLoader();
        UpdateService = new AppUpdateService();
        LibraryOrchestrator = new LibraryOrchestrator(
            LibraryRepository,
            LibraryScanner,
            CoverSyncService,
            DatabaseBackupService);

        // Strictly decoupled Online Pixiv subsystem (separate SQLite tables, HTTP clients, and in-memory image cache)
        PixivStorageRepository = new SqlitePixivStorageRepository(ConnectionFactory);
        PixivDataSyncBus = new PixivDataSyncBus();
        PixivAuthService = new PixivAuthService(
            onRefreshTokenRotated: rotatedToken => SettingsService.Update(s => s with { PixivRefreshToken = rotatedToken }));
        PixivAuthService.ConfigureRefreshToken(initialSettings.PixivRefreshToken);
        PixivApiClient = new PixivApiClient(PixivAuthService);
        PixivImageClient = new PixivImageClient();
        PixivRemoteImageLoader = new PixivRemoteImageLoader(PixivImageClient, DominantColorExtractor);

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
            PixivDataSyncBus);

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
            PixivDataSyncBus);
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
    public IMangaSource MangaSource { get; }
    public ILibraryScanner LibraryScanner { get; }

    public SkiaPageDecoder PageDecoder { get; }
    public SkiaDominantColorExtractor DominantColorExtractor { get; }
    public ICoverCacheService CoverCacheService { get; }
    public CoverSyncService CoverSyncService { get; }

    public AppSettingsService SettingsService { get; }
    public ThemeService ThemeService { get; }
    public AvaloniaFolderPickerService FolderPickerService { get; }
    public AsyncCoverImageLoader CoverImageLoader { get; }
    public AppUpdateService UpdateService { get; }
    public LibraryOrchestrator LibraryOrchestrator { get; }
    public IPixivStorageRepository PixivStorageRepository { get; }
    public PixivDataSyncBus PixivDataSyncBus { get; }
    public PixivAuthService PixivAuthService { get; }
    public PixivApiClient PixivApiClient { get; }
    public PixivImageClient PixivImageClient { get; }
    public PixivRemoteImageLoader PixivRemoteImageLoader { get; }
    public SettingsViewModel SettingsViewModel { get; }
    public MainWindowViewModel MainWindowViewModel { get; }

    /// <summary>
    /// Initializes SQLite WAL mode and schema migrations strictly off the UI thread.
    /// </summary>
    public Task InitializeAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => DatabaseInitializer.InitializeAsync(cancellationToken), cancellationToken);

    public void Dispose()
    {
        MainWindowViewModel.Dispose();
        SettingsViewModel.Dispose();
        LibraryOrchestrator.Dispose();
        PixivRemoteImageLoader.Dispose();
        PixivImageClient.Dispose();
        PixivApiClient.Dispose();
        PixivAuthService.Dispose();
        CoverImageLoader.Dispose();
        SettingsService.Dispose();
    }
}
