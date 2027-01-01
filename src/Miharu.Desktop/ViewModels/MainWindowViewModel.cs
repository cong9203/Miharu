using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Abstractions;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Downloads;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.MangaDex;
using Miharu.Infrastructure.Pixiv;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Root ViewModel for the Desktop Shell (<see cref="MainWindow"/>), managing sidebar navigation,
/// Series Details Adaptive Dynamic Color, Immersive Reader lifecycle, fullscreen state, and live library sync.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    public const double ExpandedSidebarWidth = 204.0;
    public const double CollapsedSidebarWidth = 64.0;
    private const string AllLibraryAuthorsLabel = "All Authors";
    private const string AllPixivArtistsLabel = "All Artists";
    private const string AllTagsLabel = "All Tags";

    private readonly AppSettingsService _settingsService;
    private readonly ThemeService _themeService;
    private readonly LibraryOrchestrator _orchestrator;
    private readonly AsyncCoverImageLoader _coverLoader;
    private readonly IMangaSource _mangaSource;
    private readonly SkiaPageDecoder _pageDecoder;
    private readonly AppUpdateService _updateService;
    private readonly SettingsViewModel _settingsViewModel;
    private readonly IReaderSettingsRepository _readerSettingsRepository;
    private readonly IPixivStorageRepository _pixivStorage;
    private readonly IPixivAuthService _pixivAuthService;
    private readonly IPixivApiClient _pixivApiClient;
    private readonly IPixivImageClient _pixivImageClient;
    private readonly PixivRemoteImageLoader _pixivImageLoader;
    private readonly PixivDataSyncBus _pixivSyncBus;
    private readonly DownloadQueueService _downloadQueueService;
    private readonly PixivDownloadBridge _pixivDownloadBridge;
    private readonly IMangaDexApiClient _mangaDexApiClient;
    private readonly IMangaDexImageClient _mangaDexImageClient;
    private readonly MangaDexRemoteImageLoader _mangaDexImageLoader;
    private readonly MangaDexDownloadBridge _mangaDexDownloadBridge;
    private readonly IMangaDexStorageRepository _mangaDexStorageRepository;
    private readonly MangaDexDataSyncBus _mangaDexSyncBus;
    private readonly AppToastService _toastService;
    private readonly DragDropSessionCoordinator _dragDropCoordinator = new();
    private readonly IReadOnlyDictionary<NavSection, SectionViewModelBase> _sections;
    private readonly Stack<ObservableObject> _pixivDetailStack = new();
    private readonly Stack<MangaDexManga> _mangaDexDetailHistory = new();
    private readonly List<MangaDexTagChipViewModel> _allMangaDexTagChips = [];

    private CancellationTokenSource? _refreshCts;
    private bool _isLoadingMangaDexTags;
    private bool _mangaDexTagsLoaded;
    private SeriesDetailsViewModel? _activeSeriesDetails;
    private ObservableObject? _activePixivDetail;
    private MangaDexDetailViewModel? _activeMangaDexDetail;
    private Series? _metadataFilterReturnSeries;
    private NavSection _metadataFilterReturnSection = NavSection.Library;
    private bool _readerReturnToSeriesDetails;
    private bool _readerReturnToPixivDetail;
    private bool _readerReturnToMangaDexDetail;
    private bool _startupTasksTriggered;
    private bool _disposed;
    private Guid? _editingShelfId;
    private IReadOnlyList<string> _pendingStartupArgs = [];

    [ObservableProperty]
    private bool _isDragOverlayVisible;

    [ObservableProperty]
    private MiharuIconKind _dragOverlayIcon = MiharuIconKind.BookOpenText;

    [ObservableProperty]
    private string _dragOverlayTitle = "Drop to read immediately";

    [ObservableProperty]
    private string _dragOverlaySubtitle = string.Empty;

    [ObservableProperty]
    private NavSection _selectedSection = NavSection.Library;

    [ObservableProperty]
    private Guid? _activeShelfId;

    [ObservableProperty]
    private bool _isShelfDialogOpen;

    [ObservableProperty]
    private string _shelfDialogTitle = "Add Shelf";

    [ObservableProperty]
    private string _shelfDialogConfirmLabel = "Create";

    [ObservableProperty]
    private string _shelfNameInput = string.Empty;

    [ObservableProperty]
    private string? _shelfDialogError;

    [ObservableProperty]
    private string _selectedShelfIconKey = Shelf.DefaultIconKey;

    [ObservableProperty]
    private bool _isBatchEditMetadataOpen;

    [ObservableProperty]
    private BatchEditMetadataViewModel? _batchEditMetadata;

    [ObservableProperty]
    private ObservableObject _currentContent;

    [ObservableProperty]
    private ReaderViewModel? _activeReader;

    [ObservableProperty]
    private bool _isSidebarCollapsed;

    [ObservableProperty]
    private bool _isDarkTheme;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    [ObservableProperty]
    private bool _isMaximized;

    [ObservableProperty]
    private bool _isInReaderMode;

    [ObservableProperty]
    private bool _isFullscreen;

    [ObservableProperty]
    private bool _isSettingsOpen;

    [ObservableProperty]
    private double _settingsModalWidth = 950.0;

    [ObservableProperty]
    private double _settingsModalHeight = 596.0;

    // Top Card Search State
    [ObservableProperty]
    private string _pixivSearchQuery = string.Empty;

    [ObservableProperty]
    private string _mangaDexSearchQuery = string.Empty;

    [ObservableProperty]
    private bool _showPixivInSidebar = true;

    [ObservableProperty]
    private bool _showMangaDexInSidebar = true;

    // Unified Pill Toolbar Popups, View Mode & Dynamic Filter Draft State
    [ObservableProperty]
    private bool _isFilterPopupOpen;

    [ObservableProperty]
    private bool _isViewPopupOpen;

    [ObservableProperty]
    private bool _isSortPopupOpen;

    [ObservableProperty]
    private BrowseViewMode _currentViewMode = BrowseViewMode.Large;

    [ObservableProperty]
    private string _draftFilterAuthor = AllLibraryAuthorsLabel;

    [ObservableProperty]
    private string _draftFilterTag = AllTagsLabel;

    [ObservableProperty]
    private SettingsOptionItem<ReadingStatusFilter> _draftFilterReadingStatus;

    [ObservableProperty]
    private SettingsOptionItem<string> _draftMangaDexStatus;

    [ObservableProperty]
    private SettingsOptionItem<string> _draftMangaDexDemographic;

    [ObservableProperty]
    private string _mangaDexTagSearchQuery = string.Empty;

    [ObservableProperty]
    private bool _isLoadingMangaDexTagsUi;

    [ObservableProperty]
    private bool _isResolvingMangaDexUrl;

    [ObservableProperty]
    private string? _mangaDexTagsErrorMessage;

    private bool _isSyncingToolbarDropdowns;

    [ObservableProperty]
    private IReadOnlyList<string> _pixivRatingOptions = PixivRankingsViewModel.RecommendedRatingOptions;

    [ObservableProperty]
    private string? _selectedPixivBrowseFeedOption;

    [ObservableProperty]
    private string? _selectedPixivRatingOption;

    [ObservableProperty]
    private int _activeDownloadCount;

    public MainWindowViewModel(
        AppSettingsService settingsService,
        ThemeService themeService,
        LibraryOrchestrator orchestrator,
        IFolderPickerService folderPicker,
        AsyncCoverImageLoader coverLoader,
        IMangaSource mangaSource,
        SkiaPageDecoder pageDecoder,
        AppUpdateService updateService,
        SettingsViewModel settingsViewModel,
        IReaderSettingsRepository readerSettingsRepository,
        IPixivStorageRepository pixivStorage,
        IPixivAuthService pixivAuthService,
        IPixivApiClient pixivApiClient,
        IPixivImageClient pixivImageClient,
        PixivRemoteImageLoader pixivImageLoader,
        PixivDataSyncBus pixivSyncBus,
        DownloadQueueService downloadQueueService,
        IGalleryDlToolManager galleryDlToolManager,
        PixivDownloadBridge pixivDownloadBridge,
        IMangaDexApiClient mangaDexApiClient,
        IMangaDexImageClient mangaDexImageClient,
        MangaDexRemoteImageLoader mangaDexImageLoader,
        MangaDexDownloadBridge mangaDexDownloadBridge,
        IMangaDexStorageRepository mangaDexStorageRepository,
        MangaDexDataSyncBus mangaDexSyncBus,
        AppToastService toastService)
    {
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(folderPicker);
        ArgumentNullException.ThrowIfNull(coverLoader);
        ArgumentNullException.ThrowIfNull(mangaSource);
        ArgumentNullException.ThrowIfNull(pageDecoder);
        ArgumentNullException.ThrowIfNull(updateService);
        ArgumentNullException.ThrowIfNull(settingsViewModel);
        ArgumentNullException.ThrowIfNull(readerSettingsRepository);
        ArgumentNullException.ThrowIfNull(pixivStorage);
        ArgumentNullException.ThrowIfNull(pixivAuthService);
        ArgumentNullException.ThrowIfNull(pixivApiClient);
        ArgumentNullException.ThrowIfNull(pixivImageClient);
        ArgumentNullException.ThrowIfNull(pixivImageLoader);
        ArgumentNullException.ThrowIfNull(pixivSyncBus);
        ArgumentNullException.ThrowIfNull(downloadQueueService);
        ArgumentNullException.ThrowIfNull(galleryDlToolManager);
        ArgumentNullException.ThrowIfNull(pixivDownloadBridge);
        ArgumentNullException.ThrowIfNull(mangaDexApiClient);
        ArgumentNullException.ThrowIfNull(mangaDexImageClient);
        ArgumentNullException.ThrowIfNull(mangaDexImageLoader);
        ArgumentNullException.ThrowIfNull(mangaDexDownloadBridge);
        ArgumentNullException.ThrowIfNull(mangaDexStorageRepository);
        ArgumentNullException.ThrowIfNull(mangaDexSyncBus);
        ArgumentNullException.ThrowIfNull(toastService);

        _settingsService = settingsService;
        _themeService = themeService;
        _orchestrator = orchestrator;
        _coverLoader = coverLoader;
        _mangaSource = mangaSource;
        _pageDecoder = pageDecoder;
        _updateService = updateService;
        _settingsViewModel = settingsViewModel;
        _readerSettingsRepository = readerSettingsRepository;
        _pixivStorage = pixivStorage;
        _pixivAuthService = pixivAuthService;
        _pixivApiClient = pixivApiClient;
        _pixivImageClient = pixivImageClient;
        _pixivImageLoader = pixivImageLoader;
        _pixivSyncBus = pixivSyncBus;
        _downloadQueueService = downloadQueueService;
        _pixivDownloadBridge = pixivDownloadBridge;
        _mangaDexApiClient = mangaDexApiClient;
        _mangaDexImageClient = mangaDexImageClient;
        _mangaDexImageLoader = mangaDexImageLoader;
        _mangaDexDownloadBridge = mangaDexDownloadBridge;
        _mangaDexStorageRepository = mangaDexStorageRepository;
        _mangaDexSyncBus = mangaDexSyncBus;
        _toastService = toastService;

        _showPixivInSidebar = settingsService.Current.ShowPixivInSidebar;
        _showMangaDexInSidebar = settingsService.Current.ShowMangaDexInSidebar;

        _pixivDownloadBridge.AttachNavigateToDownloader(() => Dispatcher.UIThread.Post(() => SelectSection(NavSection.Downloader)));
        _mangaDexDownloadBridge.AttachNavigateToDownloader(() => Dispatcher.UIThread.Post(() => SelectSection(NavSection.Downloader)));
        _toastService.AttachNavigateToDownloader(() => Dispatcher.UIThread.Post(NavigateToDownloaderFromToast));

        LibraryNavItem = new NavItemViewModel(NavSection.Library, "Library", MiharuIconKind.Books, new RelayCommand(() => SelectSection(NavSection.Library))) { IsSelected = true };
        ContinueReadingNavItem = new NavItemViewModel(NavSection.ContinueReading, "Continue Reading", MiharuIconKind.ClockCounterClockwise, new RelayCommand(() => SelectSection(NavSection.ContinueReading)));
        FavoritesNavItem = new NavItemViewModel(NavSection.Favorites, "Favorites", MiharuIconKind.Heart, new RelayCommand(() => SelectSection(NavSection.Favorites)));
        SettingsNavItem = new NavItemViewModel(NavSection.Settings, "Settings", MiharuIconKind.GearSix, new RelayCommand(OpenSettings));

        PrimaryNavItems = [LibraryNavItem, ContinueReadingNavItem, FavoritesNavItem];

        ReadingStatusFilterOptions =
        [
            new SettingsOptionItem<ReadingStatusFilter>(ReadingStatusFilter.All, "All"),
            new SettingsOptionItem<ReadingStatusFilter>(ReadingStatusFilter.Unread, "Unread"),
            new SettingsOptionItem<ReadingStatusFilter>(ReadingStatusFilter.Reading, "Reading"),
            new SettingsOptionItem<ReadingStatusFilter>(ReadingStatusFilter.Completed, "Completed")
        ];
        _draftFilterReadingStatus = ReadingStatusFilterOptions[0];

        MangaDexStatusFilterOptions =
        [
            new SettingsOptionItem<string>("all", "All Statuses"),
            new SettingsOptionItem<string>("ongoing", "Ongoing"),
            new SettingsOptionItem<string>("completed", "Completed"),
            new SettingsOptionItem<string>("hiatus", "Hiatus"),
            new SettingsOptionItem<string>("cancelled", "Cancelled")
        ];
        _draftMangaDexStatus = MangaDexStatusFilterOptions[0];

        MangaDexDemographicFilterOptions =
        [
            new SettingsOptionItem<string>("all", "All Demographics"),
            new SettingsOptionItem<string>(MangaDexPublicationDemographic.Shounen, "Shounen"),
            new SettingsOptionItem<string>(MangaDexPublicationDemographic.Shoujo, "Shoujo"),
            new SettingsOptionItem<string>(MangaDexPublicationDemographic.Josei, "Josei"),
            new SettingsOptionItem<string>(MangaDexPublicationDemographic.Seinen, "Seinen")
        ];
        _draftMangaDexDemographic = MangaDexDemographicFilterOptions[0];

        MangaDexContentRatingToggles =
        [
            new MangaDexContentRatingToggleViewModel(MangaDexContentRating.Safe, "Safe", true),
            new MangaDexContentRatingToggleViewModel(MangaDexContentRating.Suggestive, "Suggestive", true),
            new MangaDexContentRatingToggleViewModel(MangaDexContentRating.Erotica, "Erotica", false),
            new MangaDexContentRatingToggleViewModel(MangaDexContentRating.Pornographic, "Pornographic", false)
        ];

        BrowseViewMode initialViewMode = _settingsService.Current.BrowseViewMode;
        _currentViewMode = initialViewMode;

        LibrarySection = new LibraryViewModel(orchestrator, folderPicker, coverLoader, themeService, settingsService);
        ContinueReadingSection = new ContinueReadingViewModel(coverLoader, themeService, () => SelectSection(NavSection.Library));
        FavoritesSection = new FavoritesViewModel(orchestrator, coverLoader, themeService, settingsService, () => SelectSection(NavSection.Library));
        SettingsSection = settingsViewModel;

        PixivSavedSection = new PixivSavedViewModel(
            pixivStorage, pixivApiClient, pixivAuthService, pixivImageLoader, themeService, pixivSyncBus,
            OpenPixivArtworkDetail, QuickReadPixivArtwork, OpenPixivArtistProfile, OpenPixivSettings, initialViewMode);
        PixivFollowingSection = new PixivFollowingViewModel(
            pixivApiClient, pixivAuthService, pixivStorage, pixivImageLoader, themeService, pixivSyncBus,
            OpenPixivArtworkDetail, QuickReadPixivArtwork, OpenPixivSettings, initialViewMode);
        PixivFavoriteTagsSection = new PixivFavoriteTagsViewModel(
            pixivStorage, pixivApiClient, pixivAuthService, pixivImageLoader, themeService, pixivSyncBus,
            OpenPixivArtworkDetail, QuickReadPixivArtwork, OpenPixivSettings, initialViewMode);
        PixivRankingsSection = new PixivRankingsViewModel(
            pixivApiClient, pixivAuthService, pixivStorage, pixivImageLoader, themeService, pixivSyncBus,
            OpenPixivArtworkDetail, QuickReadPixivArtwork, OpenPixivSettings, initialViewMode);
        PixivSearchSection = new PixivSearchViewModel(
            pixivApiClient, pixivAuthService, pixivStorage, pixivImageLoader, themeService, pixivSyncBus,
            OpenPixivArtworkDetail, QuickReadPixivArtwork, OpenPixivArtistProfile, OpenPixivSettings, initialViewMode);

        PixivSection = new PixivViewModel(
            PixivSavedSection,
            PixivFollowingSection,
            PixivFavoriteTagsSection,
            PixivRankingsSection,
            PixivSearchSection,
            themeService,
            OpenPixivSettings);
        PixivSection.ActiveContextChanged += OnPixivActiveContextChanged;

        DownloaderSection = new DownloaderViewModel(
            downloadQueueService,
            galleryDlToolManager,
            mangaDexApiClient,
            mangaDexDownloadBridge,
            settingsService,
            themeService,
            OpenDownloaderSettings);

        MangaDexSection = new MangaDexViewModel(
            mangaDexApiClient,
            mangaDexImageLoader,
            mangaDexStorageRepository,
            mangaDexSyncBus,
            mangaDexDownloadBridge,
            settingsService,
            themeService,
            manga => OpenMangaDexDetail(manga, pushCurrentToHistory: false),
            entry => _ = OpenMangaDexChapterFromUpdateAsync(entry));

        MangaDexSection.PropertyChanged += OnMangaDexSectionPropertyChanged;
        MangaDexSection.FilterStateChanged += OnMangaDexFilterStateChanged;

        _sections = new Dictionary<NavSection, SectionViewModelBase>
        {
            [NavSection.Library] = LibrarySection,
            [NavSection.ContinueReading] = ContinueReadingSection,
            [NavSection.Favorites] = FavoritesSection,
            [NavSection.Settings] = SettingsSection,
            [NavSection.Pixiv] = PixivSection,
            [NavSection.Downloader] = DownloaderSection,
            [NavSection.MangaDex] = MangaDexSection
        };

        _currentContent = _sections[NavSection.Library];

        LibrarySection.SeriesOpenRequested += OnLibrarySeriesOpenRequested;
        LibrarySection.SeriesQuickReadRequested += OnSeriesQuickReadRequested;
        LibrarySection.FilterOptionsChanged += OnActiveFilterOptionsChanged;
        LibrarySection.BatchEditMetadataRequested += OnBatchEditMetadataRequested;
        LibrarySection.PropertyChanged += OnLibrarySectionPropertyChanged;
        FavoritesSection.SeriesOpenRequested += OnFavoritesSeriesOpenRequested;
        FavoritesSection.SeriesQuickReadRequested += OnSeriesQuickReadRequested;
        FavoritesSection.FilterOptionsChanged += OnActiveFilterOptionsChanged;
        FavoritesSection.BatchEditMetadataRequested += OnBatchEditMetadataRequested;
        ContinueReadingSection.ResumeRequested += OnContinueReadingResumeRequested;
        PixivSavedSection.FilterOptionsChanged += OnActiveFilterOptionsChanged;
        PixivFollowingSection.FilterOptionsChanged += OnActiveFilterOptionsChanged;
        PixivFavoriteTagsSection.FilterOptionsChanged += OnActiveFilterOptionsChanged;
        PixivRankingsSection.FilterOptionsChanged += OnActiveFilterOptionsChanged;
        PixivSearchSection.FilterOptionsChanged += OnActiveFilterOptionsChanged;
        PixivRankingsSection.ToolbarFiltersChanged += OnPixivToolbarFiltersChanged;
        PixivFollowingSection.ToolbarFiltersChanged += OnPixivToolbarFiltersChanged;
        PixivFavoriteTagsSection.ToolbarFiltersChanged += OnPixivToolbarFiltersChanged;
        PixivSearchSection.ToolbarFiltersChanged += OnPixivToolbarFiltersChanged;
        _settingsViewModel.CloseRequested += OnSettingsCloseRequested;
        _settingsService.SettingsChanged += OnSettingsChanged;

        SyncPixivToolbarDropdowns();

        SyncThemeProperties();
        _themeService.ThemeChanged += OnThemeChanged;
        _orchestrator.LibraryDataChanged += OnLibraryDataChanged;
        _downloadQueueService.JobsChanged += OnDownloadQueueChanged;
        _downloadQueueService.JobUpdated += OnDownloadQueueJobUpdated;
    }

    public event EventHandler<bool>? FullscreenRequested;

    public NavItemViewModel LibraryNavItem { get; }
    public NavItemViewModel ContinueReadingNavItem { get; }
    public NavItemViewModel FavoritesNavItem { get; }
    public NavItemViewModel SettingsNavItem { get; }

    public IReadOnlyList<NavItemViewModel> PrimaryNavItems { get; }
    public ObservableCollection<ShelfNavItemViewModel> CustomShelves { get; } = [];

    public ObservableCollection<ShelfIconOptionViewModel> ShelfIconOptions { get; } = [];
    public IReadOnlyList<SettingsOptionItem<ReadingStatusFilter>> ReadingStatusFilterOptions { get; }
    public ObservableCollection<string> FilterAuthorOptions { get; } = [AllLibraryAuthorsLabel];
    public ObservableCollection<string> FilterTagOptions { get; } = [AllTagsLabel];
    public IReadOnlyList<SettingsOptionItem<string>> MangaDexStatusFilterOptions { get; }
    public IReadOnlyList<SettingsOptionItem<string>> MangaDexDemographicFilterOptions { get; }
    public IReadOnlyList<MangaDexContentRatingToggleViewModel> MangaDexContentRatingToggles { get; }
    public ObservableCollection<MangaDexTagChipViewModel> FilteredMangaDexTagChips { get; } = [];
    public bool HasMangaDexTagsError => !string.IsNullOrWhiteSpace(MangaDexTagsErrorMessage);
    public bool HasMangaDexTagChips => FilteredMangaDexTagChips.Count > 0;

    public bool HasCustomShelves => CustomShelves.Count > 0;

    public bool CanAddShelf => CustomShelves.Count < Shelf.MaxCustomShelves;

    public bool HasShelfDialogError => !string.IsNullOrWhiteSpace(ShelfDialogError);

    public LibraryViewModel LibrarySection { get; }
    public ContinueReadingViewModel ContinueReadingSection { get; }
    public FavoritesViewModel FavoritesSection { get; }
    public SettingsViewModel SettingsSection { get; }

    public PixivSavedViewModel PixivSavedSection { get; }
    public PixivFollowingViewModel PixivFollowingSection { get; }
    public PixivFavoriteTagsViewModel PixivFavoriteTagsSection { get; }
    public PixivRankingsViewModel PixivRankingsSection { get; }
    public PixivSearchViewModel PixivSearchSection { get; }
    public PixivViewModel PixivSection { get; }
    public DownloaderViewModel DownloaderSection { get; }
    public MangaDexViewModel MangaDexSection { get; }
    public AppToastService ToastService => _toastService;

    public bool IsOnlineSectionVisible => ShowPixivInSidebar || ShowMangaDexInSidebar;

    public bool HasMangaDexSearchQuery => !string.IsNullOrWhiteSpace(MangaDexSearchQuery);

    public bool IsViewingMangaDexDetail => !IsInReaderMode && CurrentContent is MangaDexDetailViewModel;

    public MangaDexDetailViewModel? ActiveMangaDexDetail => CurrentContent as MangaDexDetailViewModel;

    public bool IsMangaDexTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, MangaDexSection);

    public bool IsMangaDexGroupActive => IsMangaDexTabActive || IsViewingMangaDexDetail;

    public bool HasActiveDownloads => ActiveDownloadCount > 0;

    public string ActiveDownloadBadgeText => ActiveDownloadCount > 99
        ? "99+"
        : ActiveDownloadCount.ToString(CultureInfo.InvariantCulture);

    public string AppVersionLabel => _updateService.CurrentVersionLabel;

    public bool HasActiveReader => ActiveReader is not null;

    public bool IsViewingSeriesDetails => !IsInReaderMode && CurrentContent is SeriesDetailsViewModel;

    public SeriesDetailsViewModel? ActiveSeriesDetails => CurrentContent as SeriesDetailsViewModel;

    public bool IsViewingPixivDetail => !IsInReaderMode && (CurrentContent is PixivArtworkDetailViewModel or PixivArtistProfileViewModel);

    public ObservableObject? ActivePixivDetail => IsViewingPixivDetail ? CurrentContent : null;

    public bool IsLibraryTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, LibrarySection);

    public bool IsFavoritesTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, FavoritesSection);

    public bool IsContinueReadingTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, ContinueReadingSection);

    public bool IsPixivTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, PixivSection);

    public bool IsDownloaderTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, DownloaderSection);

    public bool IsOnPixivBrowseSection => IsPixivTabActive;

    public bool IsPixivGroupActive => IsPixivTabActive || IsViewingPixivDetail;

    public bool HasPixivSearchQuery => !string.IsNullOrWhiteSpace(PixivSearchQuery);

    public bool IsTopCardVisible => !IsInReaderMode && !IsViewingSeriesDetails && !IsViewingPixivDetail && !IsViewingMangaDexDetail;

    public Thickness TopCardOuterMargin => IsSidebarCollapsed
        ? new Thickness(80, 8, 8, 0)
        : new Thickness(220, 8, 8, 0);

    public bool IsShowingLibraryTopControls => !IsInReaderMode &&
        (ReferenceEquals(CurrentContent, LibrarySection) || ReferenceEquals(CurrentContent, FavoritesSection));

    public bool IsShowingPixivTopControls => !IsInReaderMode && IsPixivTabActive;

    public bool IsShowingMangaDexTopControls => !IsInReaderMode && IsMangaDexTabActive;

    public bool IsShowingBrowseFilterAndSort =>
        !IsInReaderMode &&
        (ReferenceEquals(CurrentContent, FavoritesSection)
         || (ReferenceEquals(CurrentContent, LibrarySection)
             && !LibrarySection.IsShowingFolderGrid
             && !LibrarySection.ShowEmptyLibraryState
             && !LibrarySection.ShowEmptyRootsState)
         || (IsPixivTabActive && PixivSection.IsSavedSelected)
         || (IsMangaDexTabActive && !MangaDexSection.IsUpdatesSelected));

    public bool IsShowingBrowseViewSwitcher =>
        !IsInReaderMode &&
        (IsShowingBrowseFilterAndSort || IsPixivTabActive || (IsMangaDexTabActive && !MangaDexSection.IsUpdatesSelected));

    public bool IsShowingBrowseToolbarDivider =>
        IsShowingBrowseFilterAndSort || IsShowingBrowseViewSwitcher || IsShowingPixivBrowseFeedDropdown || IsShowingPixivRatingDropdown;

    public bool IsShowingPixivBrowseFeedDropdown =>
        !IsInReaderMode && IsPixivTabActive && PixivSection.IsBrowseVisible;

    public bool IsShowingPixivRatingDropdown =>
        !IsInReaderMode &&
        IsPixivTabActive &&
        (PixivSection.IsBrowseVisible
         || (PixivSection.IsSearchVisible && PixivSection.SearchSection.IsArtworkSearch)
         || PixivSection.IsFollowingVisible
         || PixivSection.IsFavoriteTagsVisible);

    public IReadOnlyList<string> PixivBrowseFeedOptions => PixivRankingsViewModel.FeedOptions;

    public bool IsShowingBrowseToolbarRightControls => IsShowingBrowseFilterAndSort;

    public bool IsShowingReadingStatusFilter => IsShowingLibraryTopControls;

    public bool IsLibraryOrPixivFilterContext => !IsMangaDexTabActive;
    public bool IsMangaDexFilterContext => IsMangaDexTabActive && !MangaDexSection.IsUpdatesSelected;
    public bool IsMangaDexRemoteFilterContext => IsMangaDexTabActive && MangaDexSection.IsRemoteBrowseTab;
    public bool IsMangaDexSavedFilterContext => IsMangaDexTabActive && MangaDexSection.IsSavedSelected;
    public double FilterPopupWidth => IsMangaDexRemoteFilterContext ? 336.0 : 288.0;

    public bool IsPixivSortContext => IsPixivTabActive && PixivSection.IsSavedSelected;

    private IPixivBrowseToolbarTarget? ActivePixivBrowseTarget =>
        CurrentContent is PixivViewModel pixivView ? pixivView.ActiveToolbarTarget : null;
    public bool IsLibrarySortContext => IsShowingLibraryTopControls;
    public bool IsMangaDexRemoteSortContext => IsMangaDexTabActive && MangaDexSection.IsRemoteBrowseTab;
    public bool IsMangaDexSavedSortContext => IsMangaDexTabActive && MangaDexSection.IsSavedSelected;
    public bool HasActiveMangaDexSearchQuery => MangaDexSection.HasActiveSearchQuery;

    public bool IsMangaDexSortLatestSelected => MangaDexSection.ActiveRemoteSortField == MangaDexBrowseSortField.LatestUploaded;
    public bool IsMangaDexSortPopularSelected => MangaDexSection.ActiveRemoteSortField == MangaDexBrowseSortField.MostFollowed;
    public bool IsMangaDexSortRatingSelected => MangaDexSection.ActiveRemoteSortField == MangaDexBrowseSortField.HighestRated;
    public bool IsMangaDexSortRelevanceSelected => MangaDexSection.ActiveRemoteSortField == MangaDexBrowseSortField.Relevance;
    public bool IsMangaDexSortAddedSelected => MangaDexSection.ActiveRemoteSortField == MangaDexBrowseSortField.RecentlyAdded;

    public bool IsMangaDexSavedSortDateSelected => MangaDexSection.ActiveSavedSortField == MangaDexSavedSortField.SavedDate;
    public bool IsMangaDexSavedSortTitleSelected => MangaDexSection.ActiveSavedSortField == MangaDexSavedSortField.Title;
    public bool IsMangaDexSavedSortUnreadSelected => MangaDexSection.ActiveSavedSortField == MangaDexSavedSortField.UnreadCount;

    public string ActiveLocalSearchQuery
    {
        get => ReferenceEquals(CurrentContent, FavoritesSection)
            ? FavoritesSection.SearchQuery
            : LibrarySection.SearchQuery;
        set
        {
            if (ReferenceEquals(CurrentContent, FavoritesSection))
            {
                FavoritesSection.SearchQuery = value;
            }
            else
            {
                LibrarySection.SearchQuery = value;
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(HasActiveLocalSearchQuery));
        }
    }

    public bool HasActiveLocalSearchQuery => !string.IsNullOrWhiteSpace(ActiveLocalSearchQuery);

    public bool HasActiveToolbarFilters => CurrentContent switch
    {
        LibraryViewModel library => library.HasActiveToolbarFilter,
        FavoritesViewModel favorites => favorites.HasActiveToolbarFilter,
        PixivViewModel pixiv => pixiv.ActiveToolbarTarget.ActiveToolbarFilter.HasActiveFilters,
        MangaDexViewModel mangaDex => mangaDex.HasActiveFilters,
        _ => false
    };

    public string ActiveViewModeLabel => CurrentViewMode switch
    {
        BrowseViewMode.Small => "Small",
        BrowseViewMode.List => "List",
        _ => "Large"
    };

    public MiharuIconKind ActiveViewModeIcon => CurrentViewMode switch
    {
        BrowseViewMode.Small => MiharuIconKind.DotsNine,
        BrowseViewMode.List => MiharuIconKind.List,
        _ => MiharuIconKind.SquaresFour
    };

    public bool IsLargeViewSelected => CurrentViewMode == BrowseViewMode.Large;
    public bool IsSmallViewSelected => CurrentViewMode == BrowseViewMode.Small;
    public bool IsListViewSelected => CurrentViewMode == BrowseViewMode.List;

    public string ActiveSortLabel
    {
        get
        {
            if (CurrentContent is MangaDexViewModel mangaDex)
            {
                return mangaDex.IsSavedSelected
                    ? mangaDex.ActiveSavedSortField.GetDisplayLabel()
                    : mangaDex.ActiveRemoteSortField.GetDisplayLabel();
            }

            if (ActivePixivBrowseTarget is { } pixiv)
            {
                return pixiv.ActiveSortField switch
                {
                    PixivSortField.Title => "Title (A–Z)",
                    PixivSortField.RecentlyAdded => "Recently Added",
                    _ => "Default"
                };
            }

            LibrarySortField sortField = CurrentContent is FavoritesViewModel favorites
                ? favorites.ActiveSortField
                : LibrarySection.ActiveSortField;

            return sortField switch
            {
                LibrarySortField.RecentlyAdded => "Recently Added",
                LibrarySortField.RecentlyRead => "Recently Read",
                _ => "Title (A–Z)"
            };
        }
    }

    public bool IsLibrarySortTitleSelected => GetActiveLibrarySortField() == LibrarySortField.Title;
    public bool IsLibrarySortRecentlyAddedSelected => GetActiveLibrarySortField() == LibrarySortField.RecentlyAdded;
    public bool IsLibrarySortRecentlyReadSelected => GetActiveLibrarySortField() == LibrarySortField.RecentlyRead;

    public bool IsPixivSortDefaultSelected => GetActivePixivSortField() == PixivSortField.Default;
    public bool IsPixivSortTitleSelected => GetActivePixivSortField() == PixivSortField.Title;
    public bool IsPixivSortRecentlyAddedSelected => GetActivePixivSortField() == PixivSortField.RecentlyAdded;

    public bool IsSortAscendingSelected => GetActiveSortDirection() == SortDirection.Ascending;
    public bool IsSortDescendingSelected => GetActiveSortDirection() == SortDirection.Descending;

    public double SidebarWidth => IsSidebarCollapsed ? CollapsedSidebarWidth : ExpandedSidebarWidth;

    public MiharuIconKind MaximizeRestoreIcon => IsMaximized ? MiharuIconKind.Copy : MiharuIconKind.Square;

    public string MaximizeRestoreTooltip => IsMaximized ? "Restore" : "Maximize";

    public void NotifyDatabaseReady()
    {
        _settingsViewModel.UpdateDatabaseStatus("Ready (SQLite WAL mode active)");
        _ = RefreshLibrarySnapshotAndRunStartupTasksAsync();
    }

    public void NotifyDatabaseError(string message) =>
        _settingsViewModel.UpdateDatabaseStatus($"Initialization error: {message}");

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _themeService.ThemeChanged -= OnThemeChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        _orchestrator.LibraryDataChanged -= OnLibraryDataChanged;
        _downloadQueueService.JobsChanged -= OnDownloadQueueChanged;
        _downloadQueueService.JobUpdated -= OnDownloadQueueJobUpdated;
        LibrarySection.SeriesOpenRequested -= OnLibrarySeriesOpenRequested;
        LibrarySection.SeriesQuickReadRequested -= OnSeriesQuickReadRequested;
        LibrarySection.FilterOptionsChanged -= OnActiveFilterOptionsChanged;
        LibrarySection.BatchEditMetadataRequested -= OnBatchEditMetadataRequested;
        LibrarySection.PropertyChanged -= OnLibrarySectionPropertyChanged;
        MangaDexSection.PropertyChanged -= OnMangaDexSectionPropertyChanged;
        MangaDexSection.FilterStateChanged -= OnMangaDexFilterStateChanged;
        FavoritesSection.SeriesOpenRequested -= OnFavoritesSeriesOpenRequested;
        FavoritesSection.SeriesQuickReadRequested -= OnSeriesQuickReadRequested;
        FavoritesSection.FilterOptionsChanged -= OnActiveFilterOptionsChanged;
        FavoritesSection.BatchEditMetadataRequested -= OnBatchEditMetadataRequested;
        ContinueReadingSection.ResumeRequested -= OnContinueReadingResumeRequested;
        PixivSection.ActiveContextChanged -= OnPixivActiveContextChanged;
        PixivSavedSection.FilterOptionsChanged -= OnActiveFilterOptionsChanged;
        PixivFollowingSection.FilterOptionsChanged -= OnActiveFilterOptionsChanged;
        PixivFavoriteTagsSection.FilterOptionsChanged -= OnActiveFilterOptionsChanged;
        PixivRankingsSection.FilterOptionsChanged -= OnActiveFilterOptionsChanged;
        PixivSearchSection.FilterOptionsChanged -= OnActiveFilterOptionsChanged;
        PixivRankingsSection.ToolbarFiltersChanged -= OnPixivToolbarFiltersChanged;
        PixivFollowingSection.ToolbarFiltersChanged -= OnPixivToolbarFiltersChanged;
        PixivFavoriteTagsSection.ToolbarFiltersChanged -= OnPixivToolbarFiltersChanged;
        PixivSearchSection.ToolbarFiltersChanged -= OnPixivToolbarFiltersChanged;
        _settingsViewModel.CloseRequested -= OnSettingsCloseRequested;

        CancellationTokenSource? cts = Interlocked.Exchange(ref _refreshCts, null);
        cts?.Cancel();
        cts?.Dispose();

        if (ActiveReader is not null)
        {
            ReaderViewModel reader = ActiveReader;
            ActiveReader = null;
            _ = DisposeReaderSafelyAsync(reader);
        }

        DisposeActiveSeriesDetails();
        ClearPixivDetailStack();
        ClearMangaDexDetailStack();
        _themeService.SetDynamicOverride(null);

        LibrarySection.Dispose();
        ContinueReadingSection.Dispose();
        FavoritesSection.Dispose();
        PixivSection.Dispose();
        PixivSavedSection.Dispose();
        PixivFollowingSection.Dispose();
        PixivFavoriteTagsSection.Dispose();
        PixivRankingsSection.Dispose();
        PixivSearchSection.Dispose();
        MangaDexSection.Dispose();
        DownloaderSection.Dispose();
    }

    private async Task RefreshLibrarySnapshotAndRunStartupTasksAsync()
    {
        await RefreshLibrarySnapshotAsync().ConfigureAwait(false);

        if (_disposed || _startupTasksTriggered)
        {
            return;
        }

        _startupTasksTriggered = true;

        try
        {
            await _downloadQueueService.InitializeAsync().ConfigureAwait(false);
            if (!_disposed)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!_disposed)
                    {
                        DownloaderSection.RefreshFromQueue();
                        ActiveDownloadCount = _downloadQueueService.GetActiveDownloadCount();
                    }
                });
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.StartupDownloaderInit", ex);
        }

        AppSettings settings = _settingsService.Current;
        IReadOnlyList<string> pendingArgs = _pendingStartupArgs;
        _pendingStartupArgs = [];

        if (pendingArgs.Count > 0)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!_disposed)
                {
                    HandleExternalArguments(pendingArgs);
                }
            });
        }
        else if (settings.StartDirectlyInLastReading)
        {
            await TryOpenLastReadingOnStartupAsync(settings).ConfigureAwait(false);
        }

        if (settings.AutoScanOnStartup)
        {
            try
            {
                await _orchestrator.RescanAllAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                CrashLogger.LogException("MainWindowViewModel.StartupAutoScan", ex);
            }
        }

        if (settings.AutoCheckUpdatesOnStartup && _updateService.IsInstalled)
        {
            try
            {
                UpdateCheckResult result = await _updateService.CheckForUpdatesAsync().ConfigureAwait(false);
                if (!_disposed)
                {
                    Dispatcher.UIThread.Post(() => _settingsViewModel.ApplyStartupUpdateCheckResult(result));
                }
            }
            catch (Exception ex)
            {
                CrashLogger.LogException("MainWindowViewModel.StartupUpdateCheck", ex);
            }
        }
    }

    private void OnThemeChanged(object? sender, EventArgs e) => SyncThemeProperties();

    private void OnLibraryDataChanged(object? sender, EventArgs e) => _ = RefreshLibrarySnapshotAsync();

    private void OnDownloadQueueChanged(object? sender, EventArgs e)
    {
        int active = _downloadQueueService.GetActiveDownloadCount();
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed)
            {
                ActiveDownloadCount = active;
            }
        });
    }

    private void OnDownloadQueueJobUpdated(object? sender, DownloadJobUpdateEventArgs e)
    {
        int active = _downloadQueueService.GetActiveDownloadCount();
        if (active != ActiveDownloadCount)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!_disposed)
                {
                    ActiveDownloadCount = active;
                }
            });
        }
    }

    private void SyncThemeProperties()
    {
        IsDarkTheme = _themeService.IsDarkTheme;
        IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;
    }
}
