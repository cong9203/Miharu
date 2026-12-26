using Miharu.Core.Abstractions;
using Miharu.Infrastructure.Archives;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.Metadata;
using Miharu.Infrastructure.Persistence;
using Miharu.Infrastructure.Scanning;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop.Services;

/// <summary>
/// Lightweight, compile-time-safe Composition Root wiring <c>Miharu.Core</c>,
/// <c>Miharu.Infrastructure</c>, <c>ThemeService</c>, and Desktop Shell ViewModels.
/// </summary>
public sealed class AppServices
{
    public AppServices()
    {
        DatabasePathProvider = DefaultDatabasePathProvider.Create();
        CachePathProvider = DefaultCachePathProvider.Create();
        ConnectionFactory = new SqliteConnectionFactory(DatabasePathProvider);
        DatabaseInitializer = new SqliteDatabaseInitializer(ConnectionFactory);
        LibraryRepository = new SqliteLibraryRepository(ConnectionFactory);

        ArchiveReader = new LocalArchiveReader();
        MetadataParser = new ComicInfoXmlParser();
        MangaSource = new LocalMangaSource(ArchiveReader);
        LibraryScanner = new LocalLibraryScanner(LibraryRepository, ArchiveReader, MetadataParser);

        PageDecoder = new SkiaPageDecoder();
        DominantColorExtractor = new SkiaDominantColorExtractor(PageDecoder);
        CoverCacheService = new SkiaCoverPipeline(CachePathProvider, MangaSource, PageDecoder, DominantColorExtractor);
        CoverSyncService = new CoverSyncService(LibraryRepository, CoverCacheService);

        ThemeService = new ThemeService();
        MainWindowViewModel = new MainWindowViewModel(ThemeService, DatabasePathProvider);
    }

    public DefaultDatabasePathProvider DatabasePathProvider { get; }
    public DefaultCachePathProvider CachePathProvider { get; }
    public SqliteConnectionFactory ConnectionFactory { get; }
    public SqliteDatabaseInitializer DatabaseInitializer { get; }
    public ILibraryRepository LibraryRepository { get; }

    public LocalArchiveReader ArchiveReader { get; }
    public IMetadataParser MetadataParser { get; }
    public IMangaSource MangaSource { get; }
    public ILibraryScanner LibraryScanner { get; }

    public SkiaPageDecoder PageDecoder { get; }
    public SkiaDominantColorExtractor DominantColorExtractor { get; }
    public ICoverCacheService CoverCacheService { get; }
    public CoverSyncService CoverSyncService { get; }

    public ThemeService ThemeService { get; }
    public MainWindowViewModel MainWindowViewModel { get; }

    /// <summary>
    /// Initializes SQLite WAL mode and schema migrations strictly off the UI thread.
    /// </summary>
    public Task InitializeAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => DatabaseInitializer.InitializeAsync(cancellationToken), cancellationToken);
}
