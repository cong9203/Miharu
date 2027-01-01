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

    partial void OnCurrentContentChanged(ObservableObject value)
    {
        CloseAllToolbarPopups();
        NotifyContentVisibilityProperties();
        NotifyToolbarStateProperties();
    }

    partial void OnIsInReaderModeChanged(bool value)
    {
        if (value)
        {
            CloseAllToolbarPopups();
        }

        NotifyContentVisibilityProperties();
        NotifyToolbarStateProperties();
    }

    partial void OnIsFilterPopupOpenChanged(bool value)
    {
        if (value)
        {
            IsViewPopupOpen = false;
            IsSortPopupOpen = false;
            RefreshFilterPopupDraftFromActiveSection();
        }
    }

    partial void OnIsViewPopupOpenChanged(bool value)
    {
        if (value)
        {
            IsFilterPopupOpen = false;
            IsSortPopupOpen = false;
        }
    }

    partial void OnIsSortPopupOpenChanged(bool value)
    {
        if (value)
        {
            IsFilterPopupOpen = false;
            IsViewPopupOpen = false;
        }
    }

    partial void OnCurrentViewModeChanged(BrowseViewMode value)
    {
        LibrarySection.SetViewMode(value);
        FavoritesSection.SetViewMode(value);
        PixivSavedSection.SetViewMode(value);
        PixivFollowingSection.SetViewMode(value);
        PixivFavoriteTagsSection.SetViewMode(value);
        PixivRankingsSection.SetViewMode(value);
        PixivSearchSection.SetViewMode(value);
        MangaDexSection.SetViewMode(value);

        OnPropertyChanged(nameof(ActiveViewModeLabel));
        OnPropertyChanged(nameof(ActiveViewModeIcon));
        OnPropertyChanged(nameof(IsLargeViewSelected));
        OnPropertyChanged(nameof(IsSmallViewSelected));
        OnPropertyChanged(nameof(IsListViewSelected));
    }

    partial void OnPixivSearchQueryChanged(string value) => OnPropertyChanged(nameof(HasPixivSearchQuery));

    partial void OnSelectedPixivBrowseFeedOptionChanged(string? value)
    {
        if (_isSyncingToolbarDropdowns || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        PixivRankingsSection.SetFeedFromLabel(value);
        SyncPixivToolbarDropdowns();
    }

    partial void OnSelectedPixivRatingOptionChanged(string? value)
    {
        if (_isSyncingToolbarDropdowns || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (PixivSection.IsBrowseVisible)
        {
            PixivRankingsSection.SetRatingFromLabel(value);
        }
        else if (PixivSection.IsSearchVisible)
        {
            PixivSearchSection.SetRatingFromLabel(value);
        }
        else if (PixivSection.IsFollowingVisible)
        {
            PixivFollowingSection.SetRatingFromLabel(value);
        }
        else if (PixivSection.IsFavoriteTagsVisible)
        {
            PixivFavoriteTagsSection.SetRatingFromLabel(value);
        }

        SyncPixivToolbarDropdowns();
    }

    private void OnPixivToolbarFiltersChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed)
            {
                SyncPixivToolbarDropdowns();
            }
        });
    }

    private void SyncPixivToolbarDropdowns()
    {
        if (_isSyncingToolbarDropdowns)
        {
            return;
        }

        _isSyncingToolbarDropdowns = true;
        try
        {
            IReadOnlyList<string> nextRatingOptions = PixivSection.IsBrowseVisible
                ? PixivRankingsSection.BrowseRatingOptions
                : PixivRankingsViewModel.RecommendedRatingOptions;

            if (!ReferenceEquals(PixivRatingOptions, nextRatingOptions))
            {
                PixivRatingOptions = nextRatingOptions;
            }

            SelectedPixivBrowseFeedOption = PixivRankingsSection.SelectedFeedLabel;

            SelectedPixivRatingOption = PixivSection.IsBrowseVisible
                ? PixivRankingsSection.SelectedRatingLabel
                : PixivSection.IsSearchVisible
                    ? PixivSearchSection.SelectedRatingLabel
                    : PixivSection.IsFollowingVisible
                        ? PixivFollowingSection.SelectedRatingLabel
                        : PixivSection.IsFavoriteTagsVisible
                            ? PixivFavoriteTagsSection.SelectedRatingLabel
                            : "All";
        }
        finally
        {
            _isSyncingToolbarDropdowns = false;
        }
    }

    private void OnPixivActiveContextChanged(object? sender, EventArgs e)
    {
        CloseAllToolbarPopups();
        SyncPixivToolbarDropdowns();
        NotifyContentVisibilityProperties();
        NotifyToolbarStateProperties();
    }

    partial void OnMangaDexSearchQueryChanged(string value)
    {
        OnPropertyChanged(nameof(HasMangaDexSearchQuery));
        if (string.IsNullOrWhiteSpace(value))
        {
            MangaDexSection.SyncSearchTextCleared();
        }
    }

    partial void OnMangaDexTagSearchQueryChanged(string value) => RebuildFilteredMangaDexTagChips();

    partial void OnMangaDexTagsErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasMangaDexTagsError));

    partial void OnShowPixivInSidebarChanged(bool value) => OnPropertyChanged(nameof(IsOnlineSectionVisible));

    partial void OnShowMangaDexInSidebarChanged(bool value) => OnPropertyChanged(nameof(IsOnlineSectionVisible));

    partial void OnShelfDialogErrorChanged(string? value) => OnPropertyChanged(nameof(HasShelfDialogError));

    partial void OnShelfNameInputChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(ShelfDialogError) && !string.IsNullOrWhiteSpace(value))
        {
            ShelfDialogError = null;
        }
    }

    private void NotifyContentVisibilityProperties()
    {
        OnPropertyChanged(nameof(IsShowingLibraryTopControls));
        OnPropertyChanged(nameof(IsShowingPixivTopControls));
        OnPropertyChanged(nameof(IsShowingMangaDexTopControls));
        OnPropertyChanged(nameof(IsShowingBrowseFilterAndSort));
        OnPropertyChanged(nameof(IsShowingBrowseViewSwitcher));
        OnPropertyChanged(nameof(IsShowingBrowseToolbarDivider));
        OnPropertyChanged(nameof(IsShowingBrowseToolbarRightControls));
        OnPropertyChanged(nameof(IsShowingPixivBrowseFeedDropdown));
        OnPropertyChanged(nameof(IsShowingPixivRatingDropdown));
        OnPropertyChanged(nameof(IsShowingReadingStatusFilter));
        OnPropertyChanged(nameof(IsLibraryOrPixivFilterContext));
        OnPropertyChanged(nameof(IsMangaDexFilterContext));
        OnPropertyChanged(nameof(IsMangaDexRemoteFilterContext));
        OnPropertyChanged(nameof(IsMangaDexSavedFilterContext));
        OnPropertyChanged(nameof(FilterPopupWidth));
        OnPropertyChanged(nameof(IsPixivSortContext));
        OnPropertyChanged(nameof(IsLibrarySortContext));
        OnPropertyChanged(nameof(IsMangaDexRemoteSortContext));
        OnPropertyChanged(nameof(IsMangaDexSavedSortContext));
        OnPropertyChanged(nameof(HasActiveMangaDexSearchQuery));
        OnPropertyChanged(nameof(IsViewingSeriesDetails));
        OnPropertyChanged(nameof(ActiveSeriesDetails));
        OnPropertyChanged(nameof(IsViewingPixivDetail));
        OnPropertyChanged(nameof(ActivePixivDetail));
        OnPropertyChanged(nameof(IsViewingMangaDexDetail));
        OnPropertyChanged(nameof(ActiveMangaDexDetail));
        OnPropertyChanged(nameof(IsLibraryTabActive));
        OnPropertyChanged(nameof(IsFavoritesTabActive));
        OnPropertyChanged(nameof(IsContinueReadingTabActive));
        OnPropertyChanged(nameof(IsPixivTabActive));
        OnPropertyChanged(nameof(IsDownloaderTabActive));
        OnPropertyChanged(nameof(IsMangaDexTabActive));
        OnPropertyChanged(nameof(IsMangaDexGroupActive));
        OnPropertyChanged(nameof(IsOnPixivBrowseSection));
        OnPropertyChanged(nameof(IsPixivGroupActive));
        OnPropertyChanged(nameof(IsTopCardVisible));
    }

    private void NotifyToolbarStateProperties()
    {
        OnPropertyChanged(nameof(ActiveLocalSearchQuery));
        OnPropertyChanged(nameof(HasActiveLocalSearchQuery));
        OnPropertyChanged(nameof(HasActiveToolbarFilters));
        OnPropertyChanged(nameof(ActiveSortLabel));
        OnPropertyChanged(nameof(IsLibrarySortTitleSelected));
        OnPropertyChanged(nameof(IsLibrarySortRecentlyAddedSelected));
        OnPropertyChanged(nameof(IsLibrarySortRecentlyReadSelected));
        OnPropertyChanged(nameof(IsPixivSortDefaultSelected));
        OnPropertyChanged(nameof(IsPixivSortTitleSelected));
        OnPropertyChanged(nameof(IsPixivSortRecentlyAddedSelected));
        OnPropertyChanged(nameof(IsMangaDexSortLatestSelected));
        OnPropertyChanged(nameof(IsMangaDexSortPopularSelected));
        OnPropertyChanged(nameof(IsMangaDexSortRatingSelected));
        OnPropertyChanged(nameof(IsMangaDexSortRelevanceSelected));
        OnPropertyChanged(nameof(IsMangaDexSortAddedSelected));
        OnPropertyChanged(nameof(IsMangaDexSavedSortDateSelected));
        OnPropertyChanged(nameof(IsMangaDexSavedSortTitleSelected));
        OnPropertyChanged(nameof(IsMangaDexSavedSortUnreadSelected));
        OnPropertyChanged(nameof(HasActiveMangaDexSearchQuery));
        OnPropertyChanged(nameof(IsSortAscendingSelected));
        OnPropertyChanged(nameof(IsSortDescendingSelected));
    }

    public void CloseAllToolbarPopups()
    {
        IsFilterPopupOpen = false;
        IsViewPopupOpen = false;
        IsSortPopupOpen = false;
    }

    [RelayCommand]
    private void ClearActiveLocalSearch() => ActiveLocalSearchQuery = string.Empty;

    [RelayCommand]
    private void ToggleFilterPopup() => IsFilterPopupOpen = !IsFilterPopupOpen;

    [RelayCommand]
    private void ToggleViewPopup() => IsViewPopupOpen = !IsViewPopupOpen;

    [RelayCommand]
    private void ToggleSortPopup() => IsSortPopupOpen = !IsSortPopupOpen;

    [RelayCommand]
    private void SelectLargeView() => ApplyViewModeSelection(BrowseViewMode.Large);

    [RelayCommand]
    private void SelectSmallView() => ApplyViewModeSelection(BrowseViewMode.Small);

    [RelayCommand]
    private void SelectListView() => ApplyViewModeSelection(BrowseViewMode.List);

    private void ApplyViewModeSelection(BrowseViewMode mode)
    {
        IsViewPopupOpen = false;
        if (CurrentViewMode != mode)
        {
            CurrentViewMode = mode;
            _settingsService.Update(s => s with { BrowseViewMode = mode });
        }
    }

    [RelayCommand]
    private void SelectLibrarySortTitle() => ApplyLibrarySort(LibrarySortField.Title, GetActiveSortDirection());

    [RelayCommand]
    private void SelectLibrarySortRecentlyAdded() => ApplyLibrarySort(LibrarySortField.RecentlyAdded, GetActiveSortDirection());

    [RelayCommand]
    private void SelectLibrarySortRecentlyRead() => ApplyLibrarySort(LibrarySortField.RecentlyRead, GetActiveSortDirection());

    [RelayCommand]
    private void SelectPixivSortDefault() => ApplyPixivSort(PixivSortField.Default, GetActiveSortDirection());

    [RelayCommand]
    private void SelectPixivSortTitle() => ApplyPixivSort(PixivSortField.Title, GetActiveSortDirection());

    [RelayCommand]
    private void SelectPixivSortRecentlyAdded() => ApplyPixivSort(PixivSortField.RecentlyAdded, GetActiveSortDirection());

    [RelayCommand]
    private void SelectSortAscending() => ApplySortDirection(SortDirection.Ascending);

    [RelayCommand]
    private void SelectSortDescending() => ApplySortDirection(SortDirection.Descending);

    [RelayCommand]
    private void SelectMangaDexSortLatest() => ApplyMangaDexRemoteSort(MangaDexBrowseSortField.LatestUploaded);

    [RelayCommand]
    private void SelectMangaDexSortPopular() => ApplyMangaDexRemoteSort(MangaDexBrowseSortField.MostFollowed);

    [RelayCommand]
    private void SelectMangaDexSortRating() => ApplyMangaDexRemoteSort(MangaDexBrowseSortField.HighestRated);

    [RelayCommand]
    private void SelectMangaDexSortRelevance() => ApplyMangaDexRemoteSort(MangaDexBrowseSortField.Relevance);

    [RelayCommand]
    private void SelectMangaDexSortAdded() => ApplyMangaDexRemoteSort(MangaDexBrowseSortField.RecentlyAdded);

    [RelayCommand]
    private void SelectMangaDexSavedSortDate() => ApplyMangaDexSavedSort(MangaDexSavedSortField.SavedDate);

    [RelayCommand]
    private void SelectMangaDexSavedSortTitle() => ApplyMangaDexSavedSort(MangaDexSavedSortField.Title);

    [RelayCommand]
    private void SelectMangaDexSavedSortUnread() => ApplyMangaDexSavedSort(MangaDexSavedSortField.UnreadCount);

    private void ApplyMangaDexRemoteSort(MangaDexBrowseSortField field)
    {
        MangaDexSection.SetRemoteSort(field, MangaDexSection.ActiveSortDirection);
        NotifyToolbarStateProperties();
        IsSortPopupOpen = false;
    }

    private void ApplyMangaDexSavedSort(MangaDexSavedSortField field)
    {
        MangaDexSection.SetSavedSort(field, MangaDexSection.ActiveSortDirection);
        NotifyToolbarStateProperties();
        IsSortPopupOpen = false;
    }

    private void ApplyLibrarySort(LibrarySortField field, SortDirection direction)
    {
        if (CurrentContent is FavoritesViewModel favorites)
        {
            favorites.SetSort(field, direction);
        }
        else
        {
            LibrarySection.SetSort(field, direction);
        }

        NotifyToolbarStateProperties();
        IsSortPopupOpen = false;
    }

    private void ApplyPixivSort(PixivSortField field, SortDirection direction)
    {
        if (ActivePixivBrowseTarget is { } pixiv)
        {
            pixiv.SetSort(field, direction);
        }

        NotifyToolbarStateProperties();
        IsSortPopupOpen = false;
    }

    private void ApplySortDirection(SortDirection direction)
    {
        if (CurrentContent is MangaDexViewModel mangaDex)
        {
            mangaDex.SetSortDirection(direction);
        }
        else if (ActivePixivBrowseTarget is { } pixiv)
        {
            pixiv.SetSort(pixiv.ActiveSortField, direction);
        }
        else if (CurrentContent is FavoritesViewModel favorites)
        {
            favorites.SetSort(favorites.ActiveSortField, direction);
        }
        else
        {
            LibrarySection.SetSort(LibrarySection.ActiveSortField, direction);
        }

        NotifyToolbarStateProperties();
        IsSortPopupOpen = false;
    }

    [RelayCommand]
    private void ApplyToolbarFilters()
    {
        if (CurrentContent is MangaDexViewModel mangaDex)
        {
            string? status = DraftMangaDexStatus?.Value;
            IReadOnlyList<string> ratings = MangaDexContentRatingToggles
                .Where(static t => t.IsSelected)
                .Select(static t => t.Value)
                .ToArray();

            if (ratings.Count == 0)
            {
                ratings = _settingsService.Current.MangaDexContentRatings;
            }

            if (mangaDex.IsSavedSelected)
            {
                mangaDex.ApplySavedFilters(status, ratings);
            }
            else
            {
                string? demographic = DraftMangaDexDemographic?.Value;
                MangaDexTag[] included = _allMangaDexTagChips
                    .Where(static c => c.IsIncluded)
                    .Select(static c => c.Tag)
                    .ToArray();
                MangaDexTag[] excluded = _allMangaDexTagChips
                    .Where(static c => c.IsExcluded)
                    .Select(static c => c.Tag)
                    .ToArray();
                mangaDex.ApplyRemoteFilters(status, demographic, ratings, included, excluded);
            }
        }
        else if (ActivePixivBrowseTarget is { } pixiv)
        {
            string? author = string.Equals(DraftFilterAuthor, AllPixivArtistsLabel, StringComparison.OrdinalIgnoreCase)
                ? null
                : DraftFilterAuthor;
            string? tag = string.Equals(DraftFilterTag, AllTagsLabel, StringComparison.OrdinalIgnoreCase)
                ? null
                : DraftFilterTag;

            pixiv.ApplyToolbarFilter(new PixivFilterCriteria(author, tag));
        }
        else if (CurrentContent is FavoritesViewModel favorites)
        {
            favorites.ApplyToolbarFilter(BuildLibraryFilterFromDraft());
        }
        else if (CurrentContent is LibraryViewModel library)
        {
            library.ApplyToolbarFilter(BuildLibraryFilterFromDraft());
        }

        NotifyToolbarStateProperties();
        IsFilterPopupOpen = false;
    }

    [RelayCommand]
    private void ResetToolbarFilters()
    {
        if (CurrentContent is MangaDexViewModel mangaDex)
        {
            mangaDex.ResetFilters();
            SyncMangaDexFilterDraftFromSection();
            NotifyToolbarStateProperties();
            return;
        }

        if (ActivePixivBrowseTarget is { } pixiv)
        {
            pixiv.ResetToolbarFilter();
            DraftFilterAuthor = AllPixivArtistsLabel;
            DraftFilterTag = AllTagsLabel;
        }
        else if (CurrentContent is FavoritesViewModel favorites)
        {
            favorites.ResetToolbarFilter();
            DraftFilterAuthor = AllLibraryAuthorsLabel;
            DraftFilterTag = AllTagsLabel;
            DraftFilterReadingStatus = ReadingStatusFilterOptions[0];
        }
        else if (CurrentContent is LibraryViewModel library)
        {
            library.ResetToolbarFilter();
            DraftFilterAuthor = AllLibraryAuthorsLabel;
            DraftFilterTag = AllTagsLabel;
            DraftFilterReadingStatus = ReadingStatusFilterOptions[0];
        }

        NotifyToolbarStateProperties();
    }

    private LibraryFilterCriteria BuildLibraryFilterFromDraft()
    {
        string? author = string.Equals(DraftFilterAuthor, AllLibraryAuthorsLabel, StringComparison.OrdinalIgnoreCase)
            ? null
            : DraftFilterAuthor;
        string? tag = string.Equals(DraftFilterTag, AllTagsLabel, StringComparison.OrdinalIgnoreCase)
            ? null
            : DraftFilterTag;
        ReadingStatusFilter status = DraftFilterReadingStatus?.Value ?? ReadingStatusFilter.All;
        return new LibraryFilterCriteria(author, tag, status);
    }

    private void RefreshFilterPopupDraftFromActiveSection()
    {
        if (CurrentContent is MangaDexViewModel)
        {
            SyncMangaDexFilterDraftFromSection();
            if (MangaDexSection.IsRemoteBrowseTab)
            {
                _ = EnsureMangaDexTagsLoadedAsync();
            }

            return;
        }

        if (ActivePixivBrowseTarget is { } pixiv)
        {
            IReadOnlyList<string> authors = pixiv.GetFilterAuthorOptions();
            IReadOnlyList<string> tags = pixiv.GetFilterTagOptions();
            PopulateFilterOptions(FilterAuthorOptions, AllPixivArtistsLabel, authors);
            PopulateFilterOptions(FilterTagOptions, AllTagsLabel, tags);

            PixivFilterCriteria applied = pixiv.ActiveToolbarFilter;
            DraftFilterAuthor = ResolveOption(FilterAuthorOptions, applied.Author, AllPixivArtistsLabel);
            DraftFilterTag = ResolveOption(FilterTagOptions, applied.Tag, AllTagsLabel);
            return;
        }

        IReadOnlyList<string> libAuthors = CurrentContent is FavoritesViewModel fav
            ? fav.GetFilterAuthorOptions()
            : LibrarySection.GetFilterAuthorOptions();
        IReadOnlyList<string> libTags = CurrentContent is FavoritesViewModel fav2
            ? fav2.GetFilterTagOptions()
            : LibrarySection.GetFilterTagOptions();
        LibraryFilterCriteria libApplied = CurrentContent is FavoritesViewModel fav3
            ? fav3.ActiveToolbarFilter
            : LibrarySection.ActiveToolbarFilter;

        PopulateFilterOptions(FilterAuthorOptions, AllLibraryAuthorsLabel, libAuthors);
        PopulateFilterOptions(FilterTagOptions, AllTagsLabel, libTags);

        DraftFilterAuthor = ResolveOption(FilterAuthorOptions, libApplied.Author, AllLibraryAuthorsLabel);
        DraftFilterTag = ResolveOption(FilterTagOptions, libApplied.Tag, AllTagsLabel);
        DraftFilterReadingStatus = ReadingStatusFilterOptions.FirstOrDefault(o => o.Value == libApplied.ReadingStatus)
            ?? ReadingStatusFilterOptions[0];
    }

    private static void PopulateFilterOptions(ObservableCollection<string> target, string allLabel, IReadOnlyList<string> values)
    {
        target.Clear();
        target.Add(allLabel);
        foreach (string value in values)
        {
            target.Add(value);
        }
    }

    private static string ResolveOption(ObservableCollection<string> options, string? selected, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(selected))
        {
            foreach (string option in options)
            {
                if (string.Equals(option, selected, StringComparison.OrdinalIgnoreCase))
                {
                    return option;
                }
            }
        }

        return fallback;
    }

    private LibrarySortField GetActiveLibrarySortField() =>
        CurrentContent is FavoritesViewModel favorites
            ? favorites.ActiveSortField
            : LibrarySection.ActiveSortField;

    private PixivSortField GetActivePixivSortField() =>
        ActivePixivBrowseTarget is { } pixiv
            ? pixiv.ActiveSortField
            : PixivSortField.Default;

    private SortDirection GetActiveSortDirection() => CurrentContent switch
    {
        MangaDexViewModel mangaDex => mangaDex.ActiveSortDirection,
        PixivViewModel pixiv => pixiv.ActiveToolbarTarget.ActiveSortDirection,
        FavoritesViewModel favorites => favorites.ActiveSortDirection,
        _ => LibrarySection.ActiveSortDirection
    };

    private void SyncMangaDexFilterDraftFromSection()
    {
        string statusValue = MangaDexSection.FilterStatus ?? "all";
        DraftMangaDexStatus = MangaDexStatusFilterOptions.FirstOrDefault(o =>
            string.Equals(o.Value, statusValue, StringComparison.OrdinalIgnoreCase)) ?? MangaDexStatusFilterOptions[0];

        string demoValue = MangaDexSection.FilterDemographic ?? "all";
        DraftMangaDexDemographic = MangaDexDemographicFilterOptions.FirstOrDefault(o =>
            string.Equals(o.Value, demoValue, StringComparison.OrdinalIgnoreCase)) ?? MangaDexDemographicFilterOptions[0];

        var activeRatings = new HashSet<string>(MangaDexSection.EffectiveContentRatings, StringComparer.OrdinalIgnoreCase);
        foreach (MangaDexContentRatingToggleViewModel toggle in MangaDexContentRatingToggles)
        {
            toggle.IsSelected = activeRatings.Contains(toggle.Value);
        }

        var includedIds = new HashSet<string>(MangaDexSection.IncludedTags.Select(static t => t.Id), StringComparer.OrdinalIgnoreCase);
        var excludedIds = new HashSet<string>(MangaDexSection.ExcludedTags.Select(static t => t.Id), StringComparer.OrdinalIgnoreCase);
        foreach (MangaDexTagChipViewModel chip in _allMangaDexTagChips)
        {
            chip.State = includedIds.Contains(chip.Tag.Id)
                ? MangaDexTagFilterState.Include
                : excludedIds.Contains(chip.Tag.Id)
                    ? MangaDexTagFilterState.Exclude
                    : MangaDexTagFilterState.Neutral;
        }

        RebuildFilteredMangaDexTagChips();
    }

    private async Task EnsureMangaDexTagsLoadedAsync()
    {
        if (_mangaDexTagsLoaded || _isLoadingMangaDexTags || _disposed)
        {
            return;
        }

        _isLoadingMangaDexTags = true;
        IsLoadingMangaDexTagsUi = true;
        MangaDexTagsErrorMessage = null;

        try
        {
            IReadOnlyList<MangaDexTag> tags = await _mangaDexApiClient.GetTagsAsync().ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            _allMangaDexTagChips.Clear();
            var includedIds = new HashSet<string>(MangaDexSection.IncludedTags.Select(static t => t.Id), StringComparer.OrdinalIgnoreCase);
            var excludedIds = new HashSet<string>(MangaDexSection.ExcludedTags.Select(static t => t.Id), StringComparer.OrdinalIgnoreCase);

            foreach (MangaDexTag tag in tags)
            {
                MangaDexTagFilterState initial = includedIds.Contains(tag.Id)
                    ? MangaDexTagFilterState.Include
                    : excludedIds.Contains(tag.Id)
                        ? MangaDexTagFilterState.Exclude
                        : MangaDexTagFilterState.Neutral;
                _allMangaDexTagChips.Add(new MangaDexTagChipViewModel(tag, initial));
            }

            _mangaDexTagsLoaded = true;
            RebuildFilteredMangaDexTagChips();
        }
        catch (Exception ex)
        {
            MangaDexTagsErrorMessage = $"Could not load tags: {ex.Message}";
        }
        finally
        {
            _isLoadingMangaDexTags = false;
            IsLoadingMangaDexTagsUi = false;
        }
    }

    private void RebuildFilteredMangaDexTagChips()
    {
        string search = MangaDexTagSearchQuery?.Trim() ?? string.Empty;
        FilteredMangaDexTagChips.Clear();

        foreach (MangaDexTagChipViewModel chip in _allMangaDexTagChips)
        {
            if (search.Length == 0 ||
                chip.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                !chip.IsNeutral)
            {
                FilteredMangaDexTagChips.Add(chip);
            }
        }

        OnPropertyChanged(nameof(HasMangaDexTagChips));
    }

    private void OnMangaDexFilterStateChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            NotifyToolbarStateProperties();
            OnPropertyChanged(nameof(HasActiveMangaDexSearchQuery));
            if (IsFilterPopupOpen && IsMangaDexFilterContext)
            {
                SyncMangaDexFilterDraftFromSection();
            }
        });
    }

    private void OnActiveFilterOptionsChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (ReferenceEquals(sender, CurrentContent))
            {
                OnPropertyChanged(nameof(HasActiveToolbarFilters));
                if (IsFilterPopupOpen)
                {
                    RefreshFilterPopupDraftFromActiveSection();
                }
            }
        });
    }

    private void OnMangaDexSectionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MangaDexViewModel.ActiveTab)
            or nameof(MangaDexViewModel.IsUpdatesSelected)
            or nameof(MangaDexViewModel.IsRemoteBrowseTab)
            or nameof(MangaDexViewModel.IsSavedSelected))
        {
            OnPropertyChanged(nameof(IsShowingBrowseFilterAndSort));
            OnPropertyChanged(nameof(IsShowingBrowseViewSwitcher));
            OnPropertyChanged(nameof(IsShowingBrowseToolbarDivider));
            OnPropertyChanged(nameof(IsShowingBrowseToolbarRightControls));
            OnPropertyChanged(nameof(IsLibraryOrPixivFilterContext));
            OnPropertyChanged(nameof(IsMangaDexFilterContext));
            OnPropertyChanged(nameof(IsMangaDexRemoteFilterContext));
            OnPropertyChanged(nameof(IsMangaDexSavedFilterContext));
            OnPropertyChanged(nameof(FilterPopupWidth));
            OnPropertyChanged(nameof(IsMangaDexRemoteSortContext));
            OnPropertyChanged(nameof(IsMangaDexSavedSortContext));
            NotifyToolbarStateProperties();
            if (!IsShowingBrowseToolbarDivider)
            {
                CloseAllToolbarPopups();
            }
        }
    }

    private void OnLibrarySectionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LibraryViewModel.IsShowingFolderGrid)
            or nameof(LibraryViewModel.ShowEmptyLibraryState)
            or nameof(LibraryViewModel.ShowEmptyRootsState))
        {
            OnPropertyChanged(nameof(IsShowingBrowseFilterAndSort));
            OnPropertyChanged(nameof(IsShowingBrowseViewSwitcher));
            OnPropertyChanged(nameof(IsShowingBrowseToolbarDivider));
            OnPropertyChanged(nameof(IsShowingBrowseToolbarRightControls));
            if (!IsShowingBrowseToolbarDivider)
            {
                CloseAllToolbarPopups();
            }
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (CurrentViewMode != settings.BrowseViewMode)
            {
                CurrentViewMode = settings.BrowseViewMode;
            }

            ShowPixivInSidebar = settings.ShowPixivInSidebar;
            ShowMangaDexInSidebar = settings.ShowMangaDexInSidebar;

            // If the user hides whichever online source is currently active, safely navigate back to Library.
            if (!settings.ShowPixivInSidebar && IsPixivGroupActive)
            {
                SelectSection(NavSection.Library);
            }
            else if (!settings.ShowMangaDexInSidebar && IsMangaDexGroupActive)
            {
                SelectSection(NavSection.Library);
            }
        });
    }

    partial void OnIsSettingsOpenChanged(bool value)
    {
        SettingsNavItem.IsSelected = value;
        if (value)
        {
            SettingsSection.IsModalOpen = true;
        }
    }

    public void NotifySettingsCloseAnimationCompleted()
    {
        if (!IsSettingsOpen)
        {
            SettingsSection.IsModalOpen = false;
        }
    }

    partial void OnIsSidebarCollapsedChanged(bool value)
    {
        OnPropertyChanged(nameof(SidebarWidth));
        OnPropertyChanged(nameof(TopCardOuterMargin));

        bool expanded = !value;
        foreach (NavItemViewModel item in PrimaryNavItems)
        {
            item.IsExpanded = expanded;
        }

        foreach (ShelfNavItemViewModel shelf in CustomShelves)
        {
            shelf.IsExpanded = expanded;
        }

        SettingsNavItem.IsExpanded = expanded;
    }

    partial void OnActiveDownloadCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasActiveDownloads));
        OnPropertyChanged(nameof(ActiveDownloadBadgeText));
    }

    partial void OnIsMaximizedChanged(bool value)
    {
        OnPropertyChanged(nameof(MaximizeRestoreIcon));
        OnPropertyChanged(nameof(MaximizeRestoreTooltip));
    }

    public void SyncFullscreenState(bool isFullscreen)
    {
        IsFullscreen = isFullscreen;
        ActiveReader?.SyncFullscreenState(isFullscreen);
    }

    /// <summary>
    /// Flushes reading progress and disposes the active reader session asynchronously.
    /// Safe to invoke from <see cref="MainWindow"/> close handling without blocking the UI thread.
    /// </summary>
    public async Task CloseActiveReaderAsync()
    {
        ReaderViewModel? reader = ActiveReader;
        if (reader is null)
        {
            return;
        }

        ActiveReader = null;
        await reader.DisposeAsync().ConfigureAwait(true);
    }

    /// <summary>
    /// Updates the centered floating Settings modal dimensions (+15% over v0.3.0: ~80.5% of host bounds,
    /// clamped within comfortable min/max limits <c>760×530</c>–<c>1288×943</c> and host viewport margin).
    /// </summary>
    public void UpdateSettingsModalBounds(double windowWidth, double windowHeight)
    {
        if (!double.IsFinite(windowWidth) || !double.IsFinite(windowHeight) || windowWidth <= 0 || windowHeight <= 0)
        {
            return;
        }

        double maxAvailableWidth = Math.Max(320.0, windowWidth - 48.0);
        double maxAvailableHeight = Math.Max(280.0, windowHeight - 48.0);

        double targetWidth = Math.Clamp(windowWidth * 0.805, 760.0, 1288.0);
        double targetHeight = Math.Clamp(windowHeight * 0.805, 530.0, 943.0);

        SettingsModalWidth = Math.Min(targetWidth, maxAvailableWidth);
        SettingsModalHeight = Math.Min(targetHeight, maxAvailableHeight);
    }

    [RelayCommand]
    private void OpenSettings()
    {
        if (IsInReaderMode)
        {
            return;
        }

        CloseAllToolbarPopups();
        IsSettingsOpen = true;
        Dispatcher.UIThread.Post(SettingsSection.OnActivated, DispatcherPriority.Background);
    }

    [RelayCommand]
    private void CloseSettings()
    {
        if (!IsSettingsOpen)
        {
            return;
        }

        if (SettingsSection.IsConfirmationOpen)
        {
            SettingsSection.CancelDialogCommand.Execute(null);
            return;
        }

        if (SettingsSection.IsLicensesDialogOpen)
        {
            SettingsSection.CloseLicensesDialogCommand.Execute(null);
            return;
        }

        if (SettingsSection.IsReleaseNotesDialogOpen)
        {
            SettingsSection.CloseReleaseNotesDialogCommand.Execute(null);
            return;
        }

        IsSettingsOpen = false;
    }

    private void OnSettingsCloseRequested(object? sender, EventArgs e) => CloseSettings();

    [RelayCommand]
    private void SelectPixiv() => SelectSection(NavSection.Pixiv);

    [RelayCommand]
    public void SubmitPixivSearch()
    {
        string query = PixivSearchQuery?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(query))
        {
            return;
        }

        if (PixivUrlParser.TryParse(query, out PixivUrlTarget? parsed) && parsed is not null)
        {
            switch (parsed.Kind)
            {
                case PixivUrlKind.Artwork when parsed.NumericId is > 0:
                    OpenPixivArtworkDetail(null, parsed.NumericId.Value);
                    return;
                case PixivUrlKind.Artist when parsed.NumericId is > 0:
                    OpenPixivArtistProfile(parsed.NumericId.Value, null);
                    return;
                case PixivUrlKind.Tag when !string.IsNullOrWhiteSpace(parsed.TagName):
                    SearchPixivByTag(parsed.TagName);
                    return;
            }
        }

        NavigateToPixivSearch(query, PixivSearchScope.Tags);
    }

    [RelayCommand]
    private void ClearPixivSearch() => PixivSearchQuery = string.Empty;

    private void OpenPixivSettings()
    {
        if (IsInReaderMode)
        {
            return;
        }

        SettingsSection.OpenCategory(SettingsCategory.OnlineSources);
        IsSettingsOpen = true;
    }

    [RelayCommand]
    private void SelectMangaDex() => SelectSection(NavSection.MangaDex);

    [RelayCommand]
    public void SubmitMangaDexSearch()
    {
        string query = MangaDexSearchQuery?.Trim() ?? string.Empty;

        if (MangaDexUrlParser.TryParse(query, out MangaDexUrlTarget? target) && target is not null)
        {
            if (target.Kind == MangaDexUrlKind.Manga)
            {
                _ = OpenMangaDexByIdAsync(target.Id);
                return;
            }

            if (target.Kind == MangaDexUrlKind.Chapter)
            {
                _ = OpenMangaDexChapterByIdAsync(target.Id);
                return;
            }
        }

        if (!IsMangaDexTabActive)
        {
            SelectSection(NavSection.MangaDex);
        }

        MangaDexSection.SubmitSearch(query);
    }

    private async Task OpenMangaDexByIdAsync(string mangaId)
    {
        if (_disposed || IsInReaderMode)
        {
            return;
        }

        IsResolvingMangaDexUrl = true;
        try
        {
            MangaDexSection.ClearError();
            MangaDexManga manga = await _mangaDexApiClient.GetMangaDetailAsync(mangaId).ConfigureAwait(true);
            if (!_disposed && !IsInReaderMode)
            {
                ClearMangaDexDetailStack();
                OpenMangaDexDetail(manga, pushCurrentToHistory: false);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.OpenMangaDexByIdAsync", ex, $"MangaId={mangaId}");
            if (!IsMangaDexTabActive)
            {
                SelectSection(NavSection.MangaDex);
            }

            MangaDexSection.SetUrlError($"Could not open MangaDex title: {ex.Message}");
        }
        finally
        {
            IsResolvingMangaDexUrl = false;
        }
    }

    private async Task OpenMangaDexChapterByIdAsync(string chapterId)
    {
        if (_disposed || IsInReaderMode)
        {
            return;
        }

        IsResolvingMangaDexUrl = true;
        try
        {
            MangaDexSection.ClearError();
            MangaDexChapterMetadataResult result = await _mangaDexApiClient.GetChapterWithMangaAsync(chapterId).ConfigureAwait(true);
            if (_disposed || IsInReaderMode)
            {
                return;
            }

            MangaDexChapter chapter = result.Chapter;
            if (chapter.IsExternalOnly)
            {
                if (!string.IsNullOrWhiteSpace(chapter.ExternalUrl))
                {
                    if (!DesktopShellLauncher.TryOpenExternalUrl(chapter.ExternalUrl, "MainWindowViewModel.ResolveMangaDexChapterAsync"))
                    {
                        if (!IsMangaDexTabActive)
                        {
                            SelectSection(NavSection.MangaDex);
                        }

                        MangaDexSection.SetUrlError("This chapter is hosted externally and could not be opened automatically.");
                    }
                }
                else
                {
                    if (!IsMangaDexTabActive)
                    {
                        SelectSection(NavSection.MangaDex);
                    }

                    MangaDexSection.SetUrlError("This chapter is hosted externally and cannot be streamed in Miharu.");
                }

                return;
            }

            MangaDexManga manga = result.Manga ?? new MangaDexManga(
                Id: chapter.MangaId,
                Title: $"MangaDex #{chapter.MangaId[..Math.Min(8, chapter.MangaId.Length)]}",
                Description: null,
                Author: null,
                Artist: null,
                Status: null,
                ContentRating: null,
                Year: null,
                CoverFileName: null,
                Tags: []);

            AppSettings settings = _settingsService.Current;
            IReadOnlyList<MangaDexChapter> readableChapters;
            try
            {
                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                string[] langs = [.. settings.MangaDexChapterLanguages];
                if (!string.IsNullOrWhiteSpace(chapter.TranslatedLanguage) &&
                    !langs.Contains(chapter.TranslatedLanguage, StringComparer.OrdinalIgnoreCase))
                {
                    langs = [.. langs, chapter.TranslatedLanguage];
                }

                MangaDexPagedResult<MangaDexChapter> feed = await _mangaDexApiClient
                    .GetMangaChaptersAsync(
                        mangaId: manga.Id,
                        languages: langs,
                        contentRatings: settings.MangaDexContentRatings,
                        ascending: true,
                        limit: 200,
                        offset: 0,
                        cancellationToken: timeoutCts.Token)
                    .ConfigureAwait(true);

                readableChapters = MangaDexChapterDeduplicator.Deduplicate(
                    feed.Items.Where(static c => !c.IsExternalOnly),
                    langs,
                    ascending: true);
            }
            catch
            {
                readableChapters = [];
            }

            if (readableChapters.Count == 0)
            {
                readableChapters = [chapter];
            }

            if (!readableChapters.Any(c => string.Equals(c.Id, chapter.Id, StringComparison.OrdinalIgnoreCase)))
            {
                readableChapters = [.. readableChapters.Append(chapter).OrderBy(static c => c.SortOrderNumber).ThenBy(static c => c.PublishAtUtc)];
            }

            MangaDexChapter target = readableChapters.First(c => string.Equals(c.Id, chapter.Id, StringComparison.OrdinalIgnoreCase));
            MangaDexReadingProgress? progress = await _mangaDexStorageRepository
                .GetChapterProgressAsync(manga.Id, target.Id)
                .ConfigureAwait(true);

            int startPage = progress is { IsCompleted: false, LastPageIndex: > 0 } && target.PageCount > 0
                ? Math.Clamp(progress.LastPageIndex, 0, target.PageCount - 1)
                : 0;

            await OpenMangaDexOnlineReaderInternalAsync(
                manga,
                readableChapters,
                target,
                initialPageIndex: startPage,
                returnToMangaDexDetail: false).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.OpenMangaDexChapterByIdAsync", ex, $"ChapterId={chapterId}");
            if (!IsMangaDexTabActive)
            {
                SelectSection(NavSection.MangaDex);
            }

            MangaDexSection.SetUrlError($"Could not open MangaDex chapter: {ex.Message}");
        }
        finally
        {
            IsResolvingMangaDexUrl = false;
        }
    }

    [RelayCommand]
    private void ClearMangaDexSearch() => MangaDexSearchQuery = string.Empty;

    private void OpenDownloaderSettings()
    {
        if (IsInReaderMode)
        {
            return;
        }

        CloseAllToolbarPopups();
        SettingsSection.OpenCategory(SettingsCategory.Downloader);
        IsSettingsOpen = true;
    }

    [RelayCommand]
    private void SelectDownloader() => SelectSection(NavSection.Downloader);

    [RelayCommand]
    private void SelectSection(NavSection section)
    {
        if (section == NavSection.Settings)
        {
            OpenSettings();
            return;
        }

        if (IsInReaderMode)
        {
            _ = ExitReaderToSectionAsync(section);
            return;
        }

        IsSettingsOpen = false;
        LibrarySection.Batch.ExitSelectionMode();
        FavoritesSection.Batch.ExitSelectionMode();
        ActiveShelfId = null;
        LibrarySection.ClearShelfSelection();
        _metadataFilterReturnSeries = null;
        LibrarySection.ClearMetadataFilterSilent();
        DisposeActiveSeriesDetails();
        ClearPixivDetailStack();
        ClearMangaDexDetailStack();
        _themeService.SetDynamicOverride(null);

        SelectedSection = section;
        CurrentContent = _sections[section];
        UpdateNavSelection(section);
        if (section == NavSection.Pixiv)
        {
            PixivSection.EnsureActiveTabLoaded();
        }
        else if (section == NavSection.MangaDex)
        {
            MangaDexSection.EnsureLoaded();
        }
    }

    [RelayCommand]
    private void OpenCreateShelfDialog()
    {
        if (!CanAddShelf || IsInReaderMode)
        {
            return;
        }

        _editingShelfId = null;
        ShelfDialogTitle = "Add Shelf";
        ShelfDialogConfirmLabel = "Create";
        ShelfNameInput = string.Empty;
        SelectedShelfIconKey = Shelf.DefaultIconKey;
        RebuildShelfIconOptions(SelectedShelfIconKey);
        ShelfDialogError = null;
        IsShelfDialogOpen = true;
    }

    [RelayCommand]
    private void CancelShelfDialog()
    {
        IsShelfDialogOpen = false;
        ShelfDialogError = null;
        _editingShelfId = null;
    }

    [RelayCommand]
    private async Task SubmitShelfDialogAsync()
    {
        string trimmed = ShelfNameInput?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            ShelfDialogError = "Please enter a shelf name.";
            return;
        }

        try
        {
            if (_editingShelfId is { } renameId)
            {
                await _orchestrator.RenameShelfAsync(renameId, trimmed, SelectedShelfIconKey).ConfigureAwait(true);
            }
            else
            {
                if (!CanAddShelf)
                {
                    ShelfDialogError = $"You can create at most {Shelf.MaxCustomShelves} custom shelves.";
                    return;
                }

                await _orchestrator.CreateShelfAsync(trimmed, SelectedShelfIconKey).ConfigureAwait(true);
            }

            IsShelfDialogOpen = false;
            ShelfDialogError = null;
            _editingShelfId = null;
        }
        catch (Exception ex)
        {
            ShelfDialogError = ex.Message;
        }
    }

    private void RebuildShelfIconOptions(string selectedKey)
    {
        string normalized = Shelf.NormalizeIconKey(selectedKey);
        ShelfIconOptions.Clear();
        foreach (ShelfIconOption option in ShelfIconHelper.Options)
        {
            ShelfIconOptions.Add(new ShelfIconOptionViewModel(
                option.Key,
                option.IconKind,
                option.Label,
                string.Equals(option.Key, normalized, StringComparison.OrdinalIgnoreCase),
                SelectShelfIcon));
        }
    }

    private void SelectShelfIcon(string iconKey)
    {
        SelectedShelfIconKey = Shelf.NormalizeIconKey(iconKey);
        foreach (ShelfIconOptionViewModel opt in ShelfIconOptions)
        {
            opt.IsSelected = string.Equals(opt.Key, SelectedShelfIconKey, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void SelectCustomShelf(Shelf shelf)
    {
        if (IsInReaderMode)
        {
            _ = ExitReaderToShelfAsync(shelf);
            return;
        }

        IsSettingsOpen = false;
        _metadataFilterReturnSeries = null;
        LibrarySection.ClearMetadataFilterSilent();
        DisposeActiveSeriesDetails();
        ClearPixivDetailStack();
        _themeService.SetDynamicOverride(null);

        ActiveShelfId = shelf.Id;
        LibrarySection.SelectShelf(shelf);
        SelectedSection = NavSection.Library;
        CurrentContent = LibrarySection;
        UpdateNavSelection(NavSection.Library);
    }

    private void OpenRenameShelfDialog(Shelf shelf)
    {
        if (IsInReaderMode)
        {
            return;
        }

        _editingShelfId = shelf.Id;
        ShelfDialogTitle = "Edit Shelf";
        ShelfDialogConfirmLabel = "Save";
        ShelfNameInput = shelf.Name;
        SelectedShelfIconKey = Shelf.NormalizeIconKey(shelf.IconKey);
        RebuildShelfIconOptions(SelectedShelfIconKey);
        ShelfDialogError = null;
        IsShelfDialogOpen = true;
    }

    private void OnBatchEditMetadataRequested(object? sender, IReadOnlyList<Guid> seriesIds)
    {
        if (seriesIds.Count == 0 || IsInReaderMode)
        {
            return;
        }

        SeriesBatchController? sourceBatch = ReferenceEquals(sender, FavoritesSection)
            ? FavoritesSection.Batch
            : LibrarySection.Batch;

        BatchEditMetadata = new BatchEditMetadataViewModel(
            seriesIds,
            _orchestrator,
            _settingsService.Current.SyncMetadataToComicInfoXml,
            onApplied: summary =>
            {
                IsBatchEditMetadataOpen = false;
                BatchEditMetadata = null;
                sourceBatch.ShowTransientStatus(summary);
            },
            onCancelled: CloseBatchEditMetadata);
        IsBatchEditMetadataOpen = true;
    }

    [RelayCommand]
    public void CloseBatchEditMetadata()
    {
        IsBatchEditMetadataOpen = false;
        BatchEditMetadata = null;
    }

    private async Task MoveShelfAsync(Guid shelfId, int delta)
    {
        int currentIndex = -1;
        for (int i = 0; i < CustomShelves.Count; i++)
        {
            if (CustomShelves[i].ShelfId == shelfId)
            {
                currentIndex = i;
                break;
            }
        }

        int targetIndex = currentIndex + delta;
        if (currentIndex < 0 || targetIndex < 0 || targetIndex >= CustomShelves.Count)
        {
            return;
        }

        List<Guid> orderedIds = CustomShelves.Select(static s => s.ShelfId).ToList();
        (orderedIds[currentIndex], orderedIds[targetIndex]) = (orderedIds[targetIndex], orderedIds[currentIndex]);

        try
        {
            await _orchestrator.ReorderShelvesAsync(orderedIds).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.MoveShelfAsync", ex, $"ShelfId={shelfId}, Delta={delta}");
        }
    }

    private async Task DeleteShelfAsync(Guid shelfId)
    {
        if (ActiveShelfId == shelfId)
        {
            ActiveShelfId = null;
            LibrarySection.ClearShelfSelection();
            if (!IsInReaderMode && !IsViewingSeriesDetails)
            {
                SelectedSection = NavSection.Library;
                CurrentContent = LibrarySection;
            }

            UpdateNavSelection(SelectedSection);
        }

        try
        {
            await _orchestrator.DeleteShelfAsync(shelfId).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.DeleteShelfAsync", ex, $"ShelfId={shelfId}");
        }
    }

    private async Task ExitReaderToShelfAsync(Shelf shelf)
    {
        try
        {
            if (IsFullscreen)
            {
                FullscreenRequested?.Invoke(this, false);
            }

            await CloseActiveReaderAsync().ConfigureAwait(true);
            IsInReaderMode = false;
            SelectCustomShelf(shelf);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.ExitReaderToShelfAsync", ex, $"ShelfId={shelf.Id}");
        }
    }

    private void SyncCustomShelves(IReadOnlyList<Shelf> shelves)
    {
        if (ActiveShelfId is { } activeId && !shelves.Any(s => s.Id == activeId))
        {
            ActiveShelfId = null;
            LibrarySection.ClearShelfSelection();
            if (!IsInReaderMode && !IsViewingSeriesDetails && SelectedSection == NavSection.Library)
            {
                CurrentContent = LibrarySection;
            }
        }

        bool expanded = !IsSidebarCollapsed;
        CustomShelves.Clear();
        for (int i = 0; i < shelves.Count; i++)
        {
            Shelf shelf = shelves[i];
            Guid capturedId = shelf.Id;
            bool isSelected = SelectedSection == NavSection.Library && ActiveShelfId == capturedId;
            bool canMoveUp = i > 0;
            bool canMoveDown = i < shelves.Count - 1;

            CustomShelves.Add(new ShelfNavItemViewModel(
                shelf: shelf,
                isSelected: isSelected,
                isExpanded: expanded,
                canMoveUp: canMoveUp,
                canMoveDown: canMoveDown,
                selectCommand: new RelayCommand(() => SelectCustomShelf(shelf)),
                renameCommand: new RelayCommand(() => OpenRenameShelfDialog(shelf)),
                moveUpCommand: new AsyncRelayCommand(() => MoveShelfAsync(capturedId, -1)),
                moveDownCommand: new AsyncRelayCommand(() => MoveShelfAsync(capturedId, +1)),
                deleteCommand: new AsyncRelayCommand(() => DeleteShelfAsync(capturedId))));
        }

        UpdateNavSelection(SelectedSection);
        OnPropertyChanged(nameof(HasCustomShelves));
        OnPropertyChanged(nameof(CanAddShelf));
    }

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

    public void NotifyDatabaseReady()
    {
        _settingsViewModel.UpdateDatabaseStatus("Ready (SQLite WAL mode active)");
        _ = RefreshLibrarySnapshotAndRunStartupTasksAsync();
    }

    public void NotifyDatabaseError(string message) =>
        _settingsViewModel.UpdateDatabaseStatus($"Initialization error: {message}");

    /// <summary>
    /// Reloads a unified <see cref="LibrarySnapshot"/> off the UI thread and pushes it to all sections.
    /// </summary>
    public async Task RefreshLibrarySnapshotAsync()
    {
        if (_disposed)
        {
            return;
        }

        var nextCts = new CancellationTokenSource();
        CancellationToken ct = nextCts.Token;
        CancellationTokenSource? previous = Interlocked.Exchange(ref _refreshCts, nextCts);
        previous?.Cancel();
        previous?.Dispose();

        try
        {
            LibrarySnapshot snapshot = await _orchestrator.LoadSnapshotAsync(ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (ct.IsCancellationRequested || _disposed)
                {
                    return;
                }

                LibrarySection.ApplySnapshot(snapshot);
                ContinueReadingSection.ApplySnapshot(snapshot);
                FavoritesSection.ApplySnapshot(snapshot);
                _settingsViewModel.ApplySnapshot(snapshot);
                SyncCustomShelves(snapshot.Shelves);
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer refresh or shutdown.
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.RefreshLibrarySnapshotAsync", ex);
            Dispatcher.UIThread.Post(() =>
                _settingsViewModel.UpdateDatabaseStatus($"Library load error: {ex.Message}"));
        }
    }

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

    private void OnLibrarySeriesOpenRequested(object? sender, Series series)
    {
        string? backOverride = LibrarySection.ActiveShelf is { } activeShelf
            ? $"Back to {activeShelf.Name}"
            : null;
        OpenSeriesDetails(series, NavSection.Library, backOverride);
    }

    private void OnFavoritesSeriesOpenRequested(object? sender, Series series) =>
        OpenSeriesDetails(series, NavSection.Favorites);

    private void OnSeriesQuickReadRequested(object? sender, Series series) =>
        _ = QuickReadSeriesAsync(series);

    private void OnContinueReadingResumeRequested(object? sender, ContinueReadingItem item) =>
        _ = OpenReaderFromContinueReadingAsync(item);

    private async Task QuickReadSeriesAsync(Series series)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            SeriesDetailsSnapshot? snapshot = await _orchestrator.LoadSeriesDetailsAsync(series.Id).ConfigureAwait(true);
            if (snapshot is null || snapshot.Chapters.Count == 0 || _disposed)
            {
                OpenSeriesDetails(series, SelectedSection);
                return;
            }

            List<Chapter> orderedChapters = SeriesDetailsViewModel.SortChaptersNaturally(snapshot.Chapters);
            Chapter? mostRecentInProgress = null;
            ReadingProgress? mostRecentInProgressData = null;
            int highestCompletedIndex = -1;

            for (int i = 0; i < orderedChapters.Count; i++)
            {
                Chapter chapter = orderedChapters[i];
                if (snapshot.ProgressByChapter.TryGetValue(chapter.Id, out ReadingProgress? progress))
                {
                    if (progress.IsCompleted)
                    {
                        highestCompletedIndex = i;
                    }
                    else if (mostRecentInProgressData is null || progress.LastReadAtUtc > mostRecentInProgressData.LastReadAtUtc)
                    {
                        mostRecentInProgress = chapter;
                        mostRecentInProgressData = progress;
                    }
                }
            }

            Chapter targetChapter;
            int startPageIndex;
            ReadingProgress? targetProgress;

            if (mostRecentInProgress is not null && mostRecentInProgressData is not null)
            {
                targetChapter = mostRecentInProgress;
                int totalPages = Math.Max(mostRecentInProgress.PageCount, mostRecentInProgressData.TotalPages);
                startPageIndex = totalPages > 0
                    ? Math.Clamp(mostRecentInProgressData.CurrentPageIndex, 0, totalPages - 1)
                    : Math.Max(0, mostRecentInProgressData.CurrentPageIndex);
                targetProgress = mostRecentInProgressData;
            }
            else if (highestCompletedIndex >= 0 && highestCompletedIndex + 1 < orderedChapters.Count)
            {
                targetChapter = orderedChapters[highestCompletedIndex + 1];
                startPageIndex = 0;
                snapshot.ProgressByChapter.TryGetValue(targetChapter.Id, out targetProgress);
            }
            else
            {
                targetChapter = orderedChapters[0];
                startPageIndex = 0;
                snapshot.ProgressByChapter.TryGetValue(targetChapter.Id, out targetProgress);
            }

            await OpenReaderInternalAsync(
                snapshot.Series,
                orderedChapters,
                targetChapter,
                startPageIndex,
                targetProgress,
                returnToSeriesDetails: false).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.QuickReadSeriesAsync", ex, $"SeriesId={series.Id}");
        }
    }

    private void OpenSeriesDetails(Series series, NavSection returnSection, string? backLabelOverride = null)
    {
        DisposeActiveSeriesDetails();

        _activeSeriesDetails = new SeriesDetailsViewModel(
            series,
            returnSection,
            _orchestrator,
            _coverLoader,
            _themeService,
            CloseSeriesDetails,
            OpenReaderFromSeriesDetails,
            OpenMetadataFilterFromSeriesDetails,
            backLabelOverride,
            () => _settingsService.Current.SyncMetadataToComicInfoXml);

        SelectedSection = returnSection;
        UpdateNavSelection(returnSection);
        _themeService.SetDynamicOverride(series.DominantColorHex);
        CurrentContent = _activeSeriesDetails;
    }

    private void OpenMetadataFilterFromSeriesDetails(MetadataFilter filter)
    {
        Series? originSeries = _activeSeriesDetails?.Series;
        NavSection originSection = _activeSeriesDetails?.ReturnSection ?? NavSection.Library;

        _metadataFilterReturnSeries = originSeries;
        _metadataFilterReturnSection = originSection;

        DisposeActiveSeriesDetails();
        _themeService.SetDynamicOverride(null);

        ActiveShelfId = null;
        LibrarySection.ApplyMetadataFilter(filter, ReturnFromMetadataFilter);
        SelectedSection = NavSection.Library;
        UpdateNavSelection(NavSection.Library);
        CurrentContent = LibrarySection;
    }

    private void ReturnFromMetadataFilter()
    {
        Series? originSeries = _metadataFilterReturnSeries;
        NavSection originSection = _metadataFilterReturnSection;
        _metadataFilterReturnSeries = null;

        if (originSeries is not null)
        {
            OpenSeriesDetails(originSeries, originSection);
        }
    }

    private void CloseSeriesDetails()
    {
        NavSection returnSection = _activeSeriesDetails?.ReturnSection ?? SelectedSection;
        DisposeActiveSeriesDetails();
        _themeService.SetDynamicOverride(null);

        SelectedSection = returnSection;
        UpdateNavSelection(returnSection);
        CurrentContent = _sections[returnSection];
    }

    private void OpenReaderFromSeriesDetails(
        Series series,
        IReadOnlyList<Chapter> orderedChapters,
        Chapter targetChapter,
        int startPageIndex,
        ReadingProgress? existingProgress)
    {
        _ = OpenReaderInternalAsync(
            series,
            orderedChapters,
            targetChapter,
            startPageIndex,
            existingProgress,
            returnToSeriesDetails: true);
    }

    private async Task OpenReaderFromContinueReadingAsync(ContinueReadingItem item)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            SeriesDetailsSnapshot? snapshot = await _orchestrator.LoadSeriesDetailsAsync(item.Series.Id).ConfigureAwait(true);
            if (snapshot is null || snapshot.Chapters.Count == 0 || _disposed)
            {
                return;
            }

            List<Chapter> orderedChapters = SeriesDetailsViewModel.SortChaptersNaturally(snapshot.Chapters);
            Chapter targetChapter = orderedChapters.FirstOrDefault(c => c.Id == item.Chapter.Id) ?? orderedChapters[0];
            int totalPages = Math.Max(targetChapter.PageCount, item.Progress.TotalPages);
            int startPageIndex = totalPages > 0
                ? Math.Clamp(item.Progress.CurrentPageIndex, 0, totalPages - 1)
                : Math.Max(0, item.Progress.CurrentPageIndex);

            await OpenReaderInternalAsync(
                snapshot.Series,
                orderedChapters,
                targetChapter,
                startPageIndex,
                item.Progress,
                returnToSeriesDetails: false).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.OpenReaderFromContinueReadingAsync", ex, $"SeriesId={item.Series.Id}");
        }
    }

    /// <summary>
    /// Stores CLI launch arguments received before the database finishes initializing so startup
    /// auto-resume is skipped in favor of the explicit Open With / CLI target.
    /// </summary>
    public void SetPendingStartupArguments(IReadOnlyList<string> args)
    {
        _pendingStartupArgs = args is { Count: > 0 } ? [.. args] : [];
    }

    /// <summary>
    /// Updates the full-window Drag-and-Drop overlay copy based on classified drag targets.
    /// </summary>
    public void UpdateDragPreview(LaunchBatchClassification classification)
    {
        if (!classification.HasAnySupported)
        {
            ClearDragPreview();
            return;
        }

        if (classification.HasLocalTargets)
        {
            string firstPath = classification.LocalPaths[0];
            string displayName = Path.GetFileName(firstPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(displayName))
            {
                displayName = firstPath;
            }

            DragOverlayIcon = Directory.Exists(firstPath) ? MiharuIconKind.FolderOpen : MiharuIconKind.BookOpenText;
            DragOverlayTitle = "Drop to read immediately";
            DragOverlaySubtitle = displayName;
        }
        else
        {
            DragOverlayIcon = MiharuIconKind.DownloadSimple;
            DragOverlayTitle = classification.Urls.Count == 1
                ? "Drop link to add to Downloader"
                : $"Drop {classification.Urls.Count} links to add to Downloader";
            DragOverlaySubtitle = classification.Urls.Count == 1
                ? classification.Urls[0].SiteName
                : "Queue all supported links in Downloader";
        }

        IsDragOverlayVisible = true;
    }

    /// <summary>
    /// Resets per-session drag classification state and clears the overlay preview.
    /// </summary>
    public void BeginDragSession()
    {
        _dragDropCoordinator.Reset();
    }

    /// <summary>
    /// Ends the active drag session, clearing cached classification state and hiding the overlay preview.
    /// </summary>
    public void EndDragSession()
    {
        _dragDropCoordinator.Reset();
        ClearDragPreview();
    }

    /// <summary>
    /// Classifies the active drag payload once per session via <see cref="DragDropSessionCoordinator"/>,
    /// updates the overlay preview, and returns whether any supported target was detected.
    /// </summary>
    public bool HandleDragOver(Func<IReadOnlyList<string>> getFilePaths, Func<string?> getFallbackText)
    {
        LaunchBatchClassification classification = _dragDropCoordinator.ClassifyDragOver(getFilePaths, getFallbackText);
        if (classification.HasAnySupported)
        {
            UpdateDragPreview(classification);
            return true;
        }

        ClearDragPreview();
        return false;
    }

    /// <summary>
    /// Finalizes a drop payload via <see cref="DragDropSessionCoordinator"/>, clears the overlay preview,
    /// and routes supported local files or URLs.
    /// </summary>
    public void HandleDrop(IReadOnlyList<string> filePaths, Func<string?> getFallbackText)
    {
        LaunchBatchClassification classification = _dragDropCoordinator.ResolveDrop(filePaths, getFallbackText);
        ClearDragPreview();
        if (classification.HasAnySupported)
        {
            RouteClassifiedLaunchBatch(classification);
        }
    }

    /// <summary>
    /// Hides the full-window Drag-and-Drop overlay.
    /// </summary>
    public void ClearDragPreview() => IsDragOverlayVisible = false;

    /// <summary>
    /// Routes CLI arguments, forwarded single-instance IPC payloads, or dropped files/folders/URLs.
    /// Local comic/PDF/image folders open directly in an ad-hoc Reader session (zero SQLite writes);
    /// all HTTP/HTTPS URLs unconditionally navigate to <c>DownloaderView</c> and enqueue.
    /// </summary>
    public void HandleExternalArguments(IReadOnlyList<string>? rawArgs)
    {
        if (_disposed || rawArgs is null || rawArgs.Count == 0)
        {
            return;
        }

        LaunchBatchClassification classification = LaunchTargetClassifier.ClassifyArguments(rawArgs);
        if (!classification.HasAnySupported)
        {
            return;
        }

        RouteClassifiedLaunchBatch(classification);
    }

    private void RouteClassifiedLaunchBatch(LaunchBatchClassification classification)
    {
        if (_disposed)
        {
            return;
        }

        if (classification.HasLocalTargets)
        {
            _ = OpenAdHocLocalPathAsync(classification.LocalPaths[0]);
            if (classification.HasUrls)
            {
                string[] urls = classification.Urls.Select(static u => u.CanonicalUrl).ToArray();
                _ = DownloaderSection.EnqueueExternalUrlsAsync(urls);
            }

            return;
        }

        if (classification.HasUrls)
        {
            CloseTransientOverlays();
            if (IsInReaderMode)
            {
                _ = ExitReaderToSectionAsync(NavSection.Downloader);
            }
            else
            {
                SelectSection(NavSection.Downloader);
            }

            string[] urls = classification.Urls.Select(static u => u.CanonicalUrl).ToArray();
            _ = DownloaderSection.EnqueueExternalUrlsAsync(urls);
        }
    }

    /// <summary>
    /// Opens a local archive (<c>.cbz</c>/<c>.zip</c>/<c>.cbr</c>/<c>.cb7</c>), <c>.pdf</c>, or image folder
    /// directly in <c>ReaderView</c> without inserting into SQLite Library tables, reading progress,
    /// per-item settings, or last-read state (uses Global Reader Settings).
    /// </summary>
    public async Task OpenAdHocLocalPathAsync(string rawPath)
    {
        if (_disposed)
        {
            return;
        }

        string path = LaunchTargetClassifier.SanitizePathArgument(rawPath);
        LaunchTargetKind kind = LaunchTargetClassifier.ClassifyLocalPath(path);
        if (kind == LaunchTargetKind.Unsupported)
        {
            return;
        }

        try
        {
            CloseTransientOverlays();
            await CloseActiveReaderAsync().ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            bool isDirectory = kind == LaunchTargetKind.LocalImageFolder;
            bool isPdf = !isDirectory && LaunchTargetClassifier.IsSupportedPdfFile(path);

            string title = isDirectory
                ? Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                : Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrWhiteSpace(title))
            {
                title = path;
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            var series = new Series(
                Id: Guid.NewGuid(),
                LibraryRootId: Guid.Empty,
                SourceType: SourceType.Local,
                ExternalId: $"adhoc:{path}",
                Title: title,
                SortTitle: title,
                Author: null,
                Tags: null,
                CoverPath: null,
                DominantColorHex: null,
                IsFavorite: false,
                PreferredReadingMode: null,
                PreferredReadingDirection: null,
                CreatedAtUtc: now,
                UpdatedAtUtc: now);

            ChapterStorageType storageType = isDirectory
                ? ChapterStorageType.Directory
                : isPdf
                    ? ChapterStorageType.Pdf
                    : ChapterStorageType.Archive;

            long fileSize = 0;
            DateTimeOffset modifiedAt = now;
            if (!isDirectory)
            {
                try
                {
                    var info = new FileInfo(path);
                    fileSize = info.Exists ? info.Length : 0;
                    modifiedAt = info.Exists ? info.LastWriteTimeUtc : now;
                }
                catch (Exception ex)
                {
                    CrashLogger.LogException("MainWindowViewModel.OpenAdHocLocalPathAsync", ex, $"Path={path}");
                }
            }

            var chapter = new Chapter(
                Id: Guid.NewGuid(),
                SeriesId: series.Id,
                SourceType: SourceType.Local,
                ExternalId: $"adhoc:{path}",
                Title: title,
                VolumeName: null,
                VolumeNumber: null,
                ChapterNumber: null,
                SortKey: "0000",
                StorageType: storageType,
                SourcePath: path,
                PageCount: 0,
                FileSizeBytes: fileSize,
                FileModifiedAtUtc: modifiedAt,
                Summary: null,
                Writer: null,
                Penciller: null,
                Tags: null,
                CreatedAtUtc: now,
                UpdatedAtUtc: now);

            _readerReturnToSeriesDetails = false;
            _readerReturnToPixivDetail = false;
            _readerReturnToMangaDexDetail = false;
            _themeService.SetDynamicOverride(null);

            ActiveReader = new ReaderViewModel(
                series,
                [chapter],
                chapter,
                initialPageIndex: 0,
                existingProgress: null,
                _mangaSource,
                _pageDecoder,
                saveProgressAsync: null,
                _themeService,
                _settingsService,
                ExitReaderAsync,
                requested => FullscreenRequested?.Invoke(this, requested),
                initialItemSettings: null,
                persistenceSourceKind: null,
                persistenceItemKey: null,
                saveItemSettingsAsync: null,
                lastReadSourceType: null,
                lastReadItemKey: null,
                saveLastReadStateAsync: null);

            ActiveReader.SyncFullscreenState(IsFullscreen);
            IsInReaderMode = true;

            if (_settingsService.Current.StartReadingInFullscreen && !IsFullscreen)
            {
                FullscreenRequested?.Invoke(this, true);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.OpenAdHocLocalPathAsync", ex, $"Path={path}");
        }
    }

    private void NavigateToDownloaderFromToast()
    {
        CloseTransientOverlays();
        if (IsInReaderMode)
        {
            _ = ExitReaderToSectionAsync(NavSection.Downloader);
        }
        else
        {
            SelectSection(NavSection.Downloader);
        }
    }

    private void CloseTransientOverlays()
    {
        CloseAllToolbarPopups();
        IsSettingsOpen = false;
        if (IsBatchEditMetadataOpen)
        {
            CloseBatchEditMetadata();
        }

        if (IsShelfDialogOpen)
        {
            IsShelfDialogOpen = false;
            ShelfDialogError = null;
        }
    }

    private async Task OpenReaderInternalAsync(
        Series series,
        IReadOnlyList<Chapter> orderedChapters,
        Chapter targetChapter,
        int startPageIndex,
        ReadingProgress? existingProgress,
        bool returnToSeriesDetails)
    {
        try
        {
            await CloseActiveReaderAsync().ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            _readerReturnToSeriesDetails = returnToSeriesDetails;
            _readerReturnToPixivDetail = false;
            _readerReturnToMangaDexDetail = false;
            _themeService.SetDynamicOverride(null);

            string seriesKey = series.Id.ToString("D");
            ReaderItemSettings? savedItemSettings = null;
            try
            {
                savedItemSettings = await _readerSettingsRepository
                    .GetReaderItemSettingsAsync(ReaderItemSourceKind.LocalSeries, seriesKey)
                    .ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                CrashLogger.LogException("MainWindowViewModel.LoadLocalReaderSettings", ex, $"SeriesId={series.Id}");
            }

            if (_disposed)
            {
                return;
            }

            ActiveReader = new ReaderViewModel(
                series,
                orderedChapters,
                targetChapter,
                startPageIndex,
                existingProgress,
                _mangaSource,
                _pageDecoder,
                _orchestrator,
                _themeService,
                _settingsService,
                ExitReaderAsync,
                requested => FullscreenRequested?.Invoke(this, requested),
                initialItemSettings: savedItemSettings,
                persistenceSourceKind: ReaderItemSourceKind.LocalSeries,
                persistenceItemKey: seriesKey,
                saveItemSettingsAsync: _readerSettingsRepository.UpsertReaderItemSettingsAsync,
                lastReadSourceType: LastReadSourceType.Library,
                lastReadItemKey: seriesKey,
                saveLastReadStateAsync: _readerSettingsRepository.UpsertLastReadStateAsync);

            ActiveReader.SyncFullscreenState(IsFullscreen);
            IsInReaderMode = true;

            if (_settingsService.Current.StartReadingInFullscreen && !IsFullscreen)
            {
                FullscreenRequested?.Invoke(this, true);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.OpenReaderInternalAsync", ex, $"SeriesId={series.Id}");
        }
    }

    private async Task TryOpenLastReadingOnStartupAsync(AppSettings settings)
    {
        try
        {
            LastReadState? lastRead = await _readerSettingsRepository.GetLastReadStateAsync().ConfigureAwait(false);
            if (_disposed || lastRead is null || string.IsNullOrWhiteSpace(lastRead.ItemKey))
            {
                return;
            }

            if (lastRead.SourceType == LastReadSourceType.Library)
            {
                if (!Guid.TryParse(lastRead.ItemKey, out Guid seriesId))
                {
                    return;
                }

                SeriesDetailsSnapshot? snapshot = await _orchestrator.LoadSeriesDetailsAsync(seriesId).ConfigureAwait(false);
                if (_disposed || snapshot is null || snapshot.Chapters.Count == 0)
                {
                    return;
                }

                List<Chapter> orderedChapters = SeriesDetailsViewModel.SortChaptersNaturally(snapshot.Chapters);
                Chapter? targetChapter = Guid.TryParse(lastRead.ChapterKey, out Guid chapterId)
                    ? orderedChapters.FirstOrDefault(c => c.Id == chapterId)
                    : null;
                targetChapter ??= orderedChapters[0];

                // Verify local source still exists on disk before launching Reader; otherwise fall back silently to Library.
                if (!File.Exists(targetChapter.SourcePath) && !Directory.Exists(targetChapter.SourcePath))
                {
                    return;
                }

                ReadingProgress? existingProgress = snapshot.ProgressByChapter.TryGetValue(targetChapter.Id, out ReadingProgress? prog)
                    ? prog
                    : null;
                int totalPages = Math.Max(targetChapter.PageCount, existingProgress?.TotalPages ?? 0);
                int startPageIndex = totalPages > 0
                    ? Math.Clamp(lastRead.PageIndex, 0, totalPages - 1)
                    : Math.Max(0, lastRead.PageIndex);

                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    if (!_disposed && !IsInReaderMode)
                    {
                        await OpenReaderInternalAsync(
                            snapshot.Series,
                            orderedChapters,
                            targetChapter,
                            startPageIndex,
                            existingProgress,
                            returnToSeriesDetails: false).ConfigureAwait(true);
                    }
                });

                return;
            }

            if (lastRead.SourceType == LastReadSourceType.Pixiv)
            {
                if (settings.StartInLastReadingLibraryOnly ||
                    string.IsNullOrWhiteSpace(settings.PixivRefreshToken) ||
                    !long.TryParse(lastRead.ItemKey, NumberStyles.Integer, CultureInfo.InvariantCulture, out long artworkId) ||
                    artworkId <= 0)
                {
                    return;
                }

                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                PixivArtwork artwork = await _pixivApiClient
                    .GetArtworkDetailAsync(artworkId, timeoutCts.Token)
                    .ConfigureAwait(false);

                if (_disposed || artwork.Pages.Count == 0)
                {
                    return;
                }

                int startPageIndex = Math.Clamp(lastRead.PageIndex, 0, artwork.Pages.Count - 1);
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    if (!_disposed && !IsInReaderMode)
                    {
                        await OpenPixivOnlineReaderInternalAsync(
                            artwork,
                            returnToPixivDetail: false,
                            initialPageIndex: startPageIndex).ConfigureAwait(true);
                    }
                });
                return;
            }

            if (lastRead.SourceType == LastReadSourceType.MangaDex)
            {
                if (settings.StartInLastReadingLibraryOnly ||
                    !settings.ShowMangaDexInSidebar ||
                    string.IsNullOrWhiteSpace(lastRead.ChapterKey))
                {
                    return;
                }

                MangaDexSavedMangaRecord? saved = await _mangaDexStorageRepository
                    .GetSavedMangaByIdAsync(lastRead.ItemKey)
                    .ConfigureAwait(false);

                if (_disposed || saved is null)
                {
                    return;
                }

                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                MangaDexPagedResult<MangaDexChapter> feed = await _mangaDexApiClient
                    .GetMangaChaptersAsync(
                        mangaId: saved.MangaId,
                        languages: settings.MangaDexChapterLanguages,
                        contentRatings: settings.MangaDexContentRatings,
                        ascending: true,
                        limit: 200,
                        offset: 0,
                        cancellationToken: timeoutCts.Token)
                    .ConfigureAwait(false);

                if (_disposed || feed.Items.Count == 0)
                {
                    return;
                }

                IReadOnlyList<MangaDexChapter> readable = MangaDexChapterDeduplicator.Deduplicate(
                    feed.Items.Where(static c => !c.IsExternalOnly),
                    settings.MangaDexChapterLanguages,
                    ascending: true);

                MangaDexChapter? target = readable.FirstOrDefault(
                    c => string.Equals(c.Id, lastRead.ChapterKey, StringComparison.OrdinalIgnoreCase));

                if (target is null)
                {
                    // Fallback: check raw feed in case the saved chapter wasn't the deduplicated winner.
                    MangaDexChapter? rawTarget = feed.Items.FirstOrDefault(
                        c => !c.IsExternalOnly && string.Equals(c.Id, lastRead.ChapterKey, StringComparison.OrdinalIgnoreCase));
                    if (rawTarget is null)
                    {
                        return;
                    }

                    target = rawTarget;
                    readable = [.. readable.Append(rawTarget).OrderBy(static c => c.SortOrderNumber).ThenBy(static c => c.PublishAtUtc)];
                }

                int startPageIndex = target.PageCount > 0
                    ? Math.Clamp(lastRead.PageIndex, 0, target.PageCount - 1)
                    : Math.Max(0, lastRead.PageIndex);

                MangaDexManga manga = saved.ToMangaDexManga();
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    if (!_disposed && !IsInReaderMode)
                    {
                        await OpenMangaDexOnlineReaderInternalAsync(
                            manga,
                            readable,
                            target,
                            initialPageIndex: startPageIndex,
                            returnToMangaDexDetail: false).ConfigureAwait(true);
                    }
                });
            }
        }
        catch (Exception ex)
        {
            // Safeguard #4: silently fall back to Library if the last-read item was deleted/moved or Pixiv is offline.
            CrashLogger.LogMessage("INFO", "MainWindowViewModel.TryOpenLastReadingOnStartupAsync", $"Skipped startup resume: {ex.Message}");
        }
    }

    private async Task ExitReaderAsync()
    {
        if (IsFullscreen)
        {
            FullscreenRequested?.Invoke(this, false);
        }

        await CloseActiveReaderAsync().ConfigureAwait(true);
        IsInReaderMode = false;

        if (_readerReturnToMangaDexDetail && _activeMangaDexDetail is not null)
        {
            CurrentContent = _activeMangaDexDetail;
            _ = _activeMangaDexDetail.RefreshProgressAndSaveStateAsync();
            return;
        }

        if (_readerReturnToPixivDetail && _activePixivDetail is not null)
        {
            if (_activePixivDetail is PixivArtworkDetailViewModel detail && !string.IsNullOrWhiteSpace(detail.DominantColorHex))
            {
                _themeService.SetDynamicOverride(detail.DominantColorHex);
            }
            else
            {
                _themeService.SetDynamicOverride(null);
            }

            CurrentContent = _activePixivDetail;
            return;
        }

        if (_readerReturnToSeriesDetails && _activeSeriesDetails is not null)
        {
            _themeService.SetDynamicOverride(_activeSeriesDetails.Series.DominantColorHex);
            CurrentContent = _activeSeriesDetails;
            _ = _activeSeriesDetails.RefreshAsync();
            return;
        }

        _themeService.SetDynamicOverride(null);
        CurrentContent = _sections[SelectedSection];
    }

    private async Task ExitReaderToSectionAsync(NavSection section)
    {
        try
        {
            if (IsFullscreen)
            {
                FullscreenRequested?.Invoke(this, false);
            }

            await CloseActiveReaderAsync().ConfigureAwait(true);
            IsInReaderMode = false;
            DisposeActiveSeriesDetails();
            ClearPixivDetailStack();
            _themeService.SetDynamicOverride(null);

            SelectedSection = section;
            UpdateNavSelection(section);
            CurrentContent = _sections[section];
            if (section == NavSection.Pixiv)
            {
                PixivSection.EnsureActiveTabLoaded();
            }
            else if (section == NavSection.Settings)
            {
                SettingsSection.OnActivated();
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.ExitReaderToSectionAsync", ex);
        }
    }

    private void NavigateToPixivSearch(string query, PixivSearchScope scope)
    {
        IsSettingsOpen = false;
        DisposeActiveSeriesDetails();
        ClearPixivDetailStack();
        _themeService.SetDynamicOverride(null);

        SelectedSection = NavSection.Pixiv;
        CurrentContent = PixivSection;
        UpdateNavSelection(NavSection.Pixiv);
        PixivSection.SubmitSearch(query, scope);
    }

    private void SearchPixivByTag(string tagName)
    {
        PixivSearchQuery = tagName;
        NavigateToPixivSearch(tagName, PixivSearchScope.Tags);
    }

    private void OpenPixivArtworkDetail(PixivArtwork? artwork, long artworkId)
    {
        string backLabel = BuildPixivBackLabel();
        if (_activePixivDetail is not null)
        {
            _pixivDetailStack.Push(_activePixivDetail);
        }

        _themeService.SetDynamicOverride(null);
        var detailVm = new PixivArtworkDetailViewModel(
            initialArtwork: artwork,
            artworkId: artworkId,
            backLabel: backLabel,
            apiClient: _pixivApiClient,
            storage: _pixivStorage,
            imageLoader: _pixivImageLoader,
            themeService: _themeService,
            syncBus: _pixivSyncBus,
            navigateBack: NavigateBackFromPixivDetail,
            readOnline: OpenPixivOnlineReader,
            openArtistProfile: OpenPixivArtistProfile,
            searchByTag: SearchPixivByTag,
            openRelatedArtwork: OpenPixivArtworkDetail,
            openPixivSettings: OpenPixivSettings);

        _activePixivDetail = detailVm;
        CurrentContent = detailVm;
    }

    private void OpenPixivArtistProfile(long artistId, PixivArtistSummary? initialSummary)
    {
        string backLabel = BuildPixivBackLabel();
        if (_activePixivDetail is not null)
        {
            _pixivDetailStack.Push(_activePixivDetail);
        }

        _themeService.SetDynamicOverride(null);
        var profileVm = new PixivArtistProfileViewModel(
            artistId: artistId,
            initialSummary: initialSummary,
            backLabel: backLabel,
            apiClient: _pixivApiClient,
            storage: _pixivStorage,
            imageLoader: _pixivImageLoader,
            syncBus: _pixivSyncBus,
            navigateBack: NavigateBackFromPixivDetail,
            openArtwork: OpenPixivArtworkDetail,
            readArtwork: QuickReadPixivArtwork,
            openPixivSettings: OpenPixivSettings);

        _activePixivDetail = profileVm;
        CurrentContent = profileVm;
    }

    private void NavigateBackFromPixivDetail()
    {
        if (_activePixivDetail is IDisposable disposable)
        {
            disposable.Dispose();
        }

        _activePixivDetail = null;

        if (_pixivDetailStack.Count > 0)
        {
            ObservableObject previous = _pixivDetailStack.Pop();
            _activePixivDetail = previous;
            if (previous is PixivArtworkDetailViewModel prevDetail && !string.IsNullOrWhiteSpace(prevDetail.DominantColorHex))
            {
                _themeService.SetDynamicOverride(prevDetail.DominantColorHex);
            }
            else
            {
                _themeService.SetDynamicOverride(null);
            }

            CurrentContent = previous;
            return;
        }

        _themeService.SetDynamicOverride(null);
        NavSection target = _sections.ContainsKey(SelectedSection) && SelectedSection != NavSection.Settings
            ? SelectedSection
            : NavSection.Pixiv;
        SelectedSection = target;
        UpdateNavSelection(target);
        CurrentContent = _sections[target];
    }

    private string BuildPixivBackLabel()
    {
        if (_activePixivDetail is PixivArtworkDetailViewModel)
        {
            return "Back to Artwork";
        }

        if (_activePixivDetail is PixivArtistProfileViewModel)
        {
            return "Back to Artist";
        }

        return SelectedSection == NavSection.Pixiv
            ? PixivSection.BackLabel
            : "Back";
    }

    private void ClearPixivDetailStack()
    {
        if (_activePixivDetail is IDisposable currentDisposable)
        {
            currentDisposable.Dispose();
        }

        _activePixivDetail = null;

        while (_pixivDetailStack.Count > 0)
        {
            if (_pixivDetailStack.Pop() is IDisposable stacked)
            {
                stacked.Dispose();
            }
        }
    }

    private void OpenPixivOnlineReader(PixivArtwork artwork)
    {
        _ = OpenPixivOnlineReaderInternalAsync(artwork, returnToPixivDetail: true);
    }

    private void QuickReadPixivArtwork(PixivArtwork? artwork, long artworkId)
    {
        if (artwork is not null && artwork.Pages.Count > 0)
        {
            _ = OpenPixivOnlineReaderInternalAsync(artwork, returnToPixivDetail: IsViewingPixivDetail);
            return;
        }

        _ = QuickReadPixivArtworkByIdAsync(artworkId);
    }

    private async Task QuickReadPixivArtworkByIdAsync(long artworkId)
    {
        if (_disposed)
        {
            return;
        }

        if (!_pixivAuthService.HasRefreshToken)
        {
            OpenPixivArtworkDetail(null, artworkId);
            return;
        }

        try
        {
            PixivArtwork fetched = await _pixivApiClient.GetArtworkDetailAsync(artworkId).ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            await OpenPixivOnlineReaderInternalAsync(fetched, returnToPixivDetail: IsViewingPixivDetail).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.QuickReadPixivArtworkByIdAsync", ex, $"ArtworkId={artworkId}");
            if (!_disposed)
            {
                OpenPixivArtworkDetail(null, artworkId);
            }
        }
    }

    private async Task OpenPixivOnlineReaderInternalAsync(
        PixivArtwork artwork,
        bool returnToPixivDetail,
        int initialPageIndex = 0)
    {
        try
        {
            await CloseActiveReaderAsync().ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            AppSettings settings = _settingsService.Current;
            var onlineSource = new PixivOnlineMangaSource(artwork, settings.PixivReadingQuality, _pixivImageClient);

            Guid ephemeralSeriesId = Guid.NewGuid();
            Guid ephemeralChapterId = Guid.NewGuid();
            int pageCount = Math.Max(1, artwork.Pages.Count);
            int clampedStartPage = Math.Clamp(initialPageIndex, 0, Math.Max(0, pageCount - 1));
            string artworkKey = artwork.Id.ToString(CultureInfo.InvariantCulture);

            // Only Saved Pixiv artworks persist per-item Reader settings; unsaved artworks use Global Settings only.
            bool isSavedArtwork = false;
            ReaderItemSettings? savedItemSettings = null;
            try
            {
                isSavedArtwork = await _pixivStorage.IsArtworkSavedAsync(artwork.Id).ConfigureAwait(true);
                if (isSavedArtwork)
                {
                    savedItemSettings = await _readerSettingsRepository
                        .GetReaderItemSettingsAsync(ReaderItemSourceKind.PixivSavedArtwork, artworkKey)
                        .ConfigureAwait(true);
                }
            }
            catch (Exception ex)
            {
                CrashLogger.LogException("MainWindowViewModel.LoadPixivReaderSettings", ex, $"ArtworkId={artwork.Id}");
            }

            if (_disposed)
            {
                return;
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            var ephemeralSeries = new Series(
                Id: ephemeralSeriesId,
                LibraryRootId: Guid.Empty,
                SourceType: SourceType.Online,
                ExternalId: $"pixiv:{artwork.Id}",
                Title: artwork.Title,
                SortTitle: artwork.Title,
                Author: artwork.Artist.Name,
                Tags: null,
                CoverPath: null,
                DominantColorHex: null,
                IsFavorite: false,
                PreferredReadingMode: null,
                PreferredReadingDirection: null,
                CreatedAtUtc: artwork.CreatedAtUtc,
                UpdatedAtUtc: now);

            var ephemeralChapter = new Chapter(
                Id: ephemeralChapterId,
                SeriesId: ephemeralSeriesId,
                SourceType: SourceType.Online,
                ExternalId: $"pixiv:{artwork.Id}:p",
                Title: artwork.Artist.Name,
                VolumeName: null,
                VolumeNumber: null,
                ChapterNumber: null,
                SortKey: "0001",
                StorageType: ChapterStorageType.Directory,
                SourcePath: $"https://www.pixiv.net/artworks/{artwork.Id}",
                PageCount: pageCount,
                FileSizeBytes: 0,
                FileModifiedAtUtc: artwork.CreatedAtUtc,
                Summary: null,
                Writer: artwork.Artist.Name,
                Penciller: null,
                Tags: null,
                CreatedAtUtc: artwork.CreatedAtUtc,
                UpdatedAtUtc: now);

            _readerReturnToSeriesDetails = false;
            _readerReturnToPixivDetail = returnToPixivDetail;
            _readerReturnToMangaDexDetail = false;
            _themeService.SetDynamicOverride(null);

            ActiveReader = new ReaderViewModel(
                series: ephemeralSeries,
                chapters: [ephemeralChapter],
                initialChapter: ephemeralChapter,
                initialPageIndex: clampedStartPage,
                existingProgress: null,
                mangaSource: onlineSource,
                pageDecoder: _pageDecoder,
                saveProgressAsync: null,
                themeService: _themeService,
                settingsService: _settingsService,
                onExitRequested: ExitReaderAsync,
                onFullscreenRequested: requested => FullscreenRequested?.Invoke(this, requested),
                forwardPreloadNextPages: settings.PixivPreloadNextPages,
                initialItemSettings: isSavedArtwork ? savedItemSettings : null,
                persistenceSourceKind: isSavedArtwork ? ReaderItemSourceKind.PixivSavedArtwork : null,
                persistenceItemKey: isSavedArtwork ? artworkKey : null,
                saveItemSettingsAsync: isSavedArtwork ? _readerSettingsRepository.UpsertReaderItemSettingsAsync : null,
                lastReadSourceType: LastReadSourceType.Pixiv,
                lastReadItemKey: artworkKey,
                saveLastReadStateAsync: _readerSettingsRepository.UpsertLastReadStateAsync);

            ActiveReader.SyncFullscreenState(IsFullscreen);
            IsInReaderMode = true;

            if (settings.StartReadingInFullscreen && !IsFullscreen)
            {
                FullscreenRequested?.Invoke(this, true);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.OpenPixivOnlineReaderInternalAsync", ex, $"ArtworkId={artwork.Id}");
        }
    }

    private static async Task DisposeReaderSafelyAsync(ReaderViewModel reader)
    {
        try
        {
            await reader.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.DisposeReaderSafelyAsync", ex);
        }
    }

    private void UpdateNavSelection(NavSection section)
    {
        foreach (NavItemViewModel item in PrimaryNavItems)
        {
            item.IsSelected = item.Section == NavSection.Library
                ? section == NavSection.Library && ActiveShelfId is null
                : item.Section == section;
        }

        foreach (ShelfNavItemViewModel shelf in CustomShelves)
        {
            shelf.IsSelected = section == NavSection.Library && ActiveShelfId == shelf.ShelfId;
        }

        SettingsNavItem.IsSelected = section == NavSection.Settings;
    }

    private void OpenMangaDexDetail(MangaDexManga manga, bool pushCurrentToHistory = false)
    {
        if (IsInReaderMode || _disposed)
        {
            return;
        }

        string backLabel = "MangaDex";
        if (pushCurrentToHistory && _activeMangaDexDetail is not null)
        {
            MangaDexManga previous = _activeMangaDexDetail.CurrentManga;
            _mangaDexDetailHistory.Push(previous);
            backLabel = previous.Title.Length > 28 ? previous.Title[..28] + "…" : previous.Title;
        }
        else if (!pushCurrentToHistory)
        {
            _mangaDexDetailHistory.Clear();
        }
        else if (_mangaDexDetailHistory.Count > 0)
        {
            string prevTitle = _mangaDexDetailHistory.Peek().Title;
            backLabel = prevTitle.Length > 28 ? prevTitle[..28] + "…" : prevTitle;
        }

        DisposeActiveMangaDexDetail();
        _themeService.SetDynamicOverride(null);

        _activeMangaDexDetail = new MangaDexDetailViewModel(
            initialManga: manga,
            backButtonLabel: backLabel,
            apiClient: _mangaDexApiClient,
            imageLoader: _mangaDexImageLoader,
            downloadBridge: _mangaDexDownloadBridge,
            storageRepository: _mangaDexStorageRepository,
            syncBus: _mangaDexSyncBus,
            settingsService: _settingsService,
            themeService: _themeService,
            goBack: NavigateBackFromMangaDexDetail,
            openChapterInReader: (m, chapters, target, startPage) =>
                _ = OpenMangaDexOnlineReaderInternalAsync(m, chapters, target, startPage, returnToMangaDexDetail: true),
            openRelatedManga: related => OpenMangaDexDetail(related, pushCurrentToHistory: true),
            filterByTag: FilterMangaDexByTag,
            filterByCreator: FilterMangaDexByCreator);

        CurrentContent = _activeMangaDexDetail;
    }

    private void FilterMangaDexByTag(MangaDexTag tag)
    {
        if (_disposed)
        {
            return;
        }

        ClearMangaDexDetailStack();
        _themeService.SetDynamicOverride(null);
        MangaDexSearchQuery = string.Empty;
        SelectedSection = NavSection.MangaDex;
        CurrentContent = MangaDexSection;
        UpdateNavSelection(NavSection.MangaDex);
        MangaDexSection.ApplyTagFilter(tag);
    }

    private void FilterMangaDexByCreator(string creatorId, string creatorName, bool isArtist)
    {
        if (_disposed)
        {
            return;
        }

        ClearMangaDexDetailStack();
        _themeService.SetDynamicOverride(null);
        MangaDexSearchQuery = string.Empty;
        SelectedSection = NavSection.MangaDex;
        CurrentContent = MangaDexSection;
        UpdateNavSelection(NavSection.MangaDex);
        MangaDexSection.ApplyCreatorFilter(creatorId, creatorName, isArtist);
    }

    private async Task OpenMangaDexChapterFromUpdateAsync(MangaDexUpdateEntry entry)
    {
        if (IsInReaderMode || _disposed || entry.IsExternalOnly)
        {
            return;
        }

        try
        {
            AppSettings settings = _settingsService.Current;
            MangaDexSavedMangaRecord? saved = await _mangaDexStorageRepository
                .GetSavedMangaByIdAsync(entry.MangaId)
                .ConfigureAwait(true);

            MangaDexManga manga = saved?.ToMangaDexManga() ?? new MangaDexManga(
                Id: entry.MangaId,
                Title: entry.MangaTitle,
                Description: null,
                Author: null,
                Artist: null,
                Status: null,
                ContentRating: null,
                Year: null,
                CoverFileName: null,
                Tags: []);

            IReadOnlyList<MangaDexChapter> readableChapters;
            try
            {
                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                MangaDexPagedResult<MangaDexChapter> feed = await _mangaDexApiClient
                    .GetMangaChaptersAsync(
                        mangaId: entry.MangaId,
                        languages: settings.MangaDexChapterLanguages,
                        contentRatings: settings.MangaDexContentRatings,
                        ascending: true,
                        limit: 200,
                        offset: 0,
                        cancellationToken: timeoutCts.Token)
                    .ConfigureAwait(true);

                readableChapters = MangaDexChapterDeduplicator.Deduplicate(
                    feed.Items.Where(static c => !c.IsExternalOnly),
                    settings.MangaDexChapterLanguages,
                    ascending: true);
            }
            catch
            {
                readableChapters = [];
            }

            MangaDexChapter clickedChapter = entry.ToMangaDexChapter();
            if (readableChapters.Count == 0)
            {
                readableChapters = [clickedChapter];
            }

            MangaDexChapter target = readableChapters.FirstOrDefault(
                c => string.Equals(c.Id, clickedChapter.Id, StringComparison.OrdinalIgnoreCase)) ?? clickedChapter;

            if (!readableChapters.Any(c => string.Equals(c.Id, target.Id, StringComparison.OrdinalIgnoreCase)))
            {
                readableChapters = [.. readableChapters.Append(target).OrderBy(static c => c.SortOrderNumber).ThenBy(static c => c.PublishAtUtc)];
            }

            MangaDexReadingProgress? existing = await _mangaDexStorageRepository
                .GetChapterProgressAsync(entry.MangaId, target.Id)
                .ConfigureAwait(true);

            int startPage = existing is { IsCompleted: false, LastPageIndex: > 0 } && target.PageCount > 0
                ? Math.Clamp(existing.LastPageIndex, 0, target.PageCount - 1)
                : 0;

            await OpenMangaDexOnlineReaderInternalAsync(
                manga,
                readableChapters,
                target,
                initialPageIndex: startPage,
                returnToMangaDexDetail: false).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.OpenMangaDexChapterFromUpdateAsync", ex, $"ChapterId={entry.ChapterId}");
        }
    }

    private void NavigateBackFromMangaDexDetail()
    {
        if (_mangaDexDetailHistory.Count > 0)
        {
            MangaDexManga previous = _mangaDexDetailHistory.Pop();
            OpenMangaDexDetail(previous, pushCurrentToHistory: false);
            return;
        }

        DisposeActiveMangaDexDetail();
        _themeService.SetDynamicOverride(null);
        SelectedSection = NavSection.MangaDex;
        CurrentContent = MangaDexSection;
        UpdateNavSelection(NavSection.MangaDex);
    }

    private void ClearMangaDexDetailStack()
    {
        _mangaDexDetailHistory.Clear();
        DisposeActiveMangaDexDetail();
    }

    private void DisposeActiveMangaDexDetail()
    {
        _activeMangaDexDetail?.Dispose();
        _activeMangaDexDetail = null;
    }

    private async Task OpenMangaDexOnlineReaderInternalAsync(
        MangaDexManga manga,
        IReadOnlyList<MangaDexChapter> ascendingReadableChapters,
        MangaDexChapter targetChapter,
        int initialPageIndex = 0,
        bool returnToMangaDexDetail = true)
    {
        try
        {
            await CloseActiveReaderAsync().ConfigureAwait(true);
            if (_disposed || ascendingReadableChapters.Count == 0)
            {
                return;
            }

            AppSettings settings = _settingsService.Current;
            var onlineSource = new MangaDexOnlineMangaSource(
                _mangaDexApiClient,
                _mangaDexImageClient,
                () => _settingsService.Current.MangaDexReadingQuality);

            Guid ephemeralSeriesId = Guid.NewGuid();
            DateTimeOffset now = DateTimeOffset.UtcNow;

            var ephemeralSeries = new Series(
                Id: ephemeralSeriesId,
                LibraryRootId: Guid.Empty,
                SourceType: SourceType.Online,
                ExternalId: $"mangadex:{manga.Id}",
                Title: manga.Title,
                SortTitle: manga.Title,
                Author: manga.PrimaryCreator,
                Tags: null,
                CoverPath: null,
                DominantColorHex: null,
                IsFavorite: false,
                PreferredReadingMode: null,
                PreferredReadingDirection: null,
                CreatedAtUtc: now,
                UpdatedAtUtc: now);

            var readerChapters = new List<Chapter>(ascendingReadableChapters.Count);
            var chapterGuidToMdId = new Dictionary<Guid, string>(ascendingReadableChapters.Count);
            Chapter? initialChapter = null;

            for (int i = 0; i < ascendingReadableChapters.Count; i++)
            {
                MangaDexChapter mdCh = ascendingReadableChapters[i];
                Guid chapterGuid = Guid.NewGuid();
                var chapter = new Chapter(
                    Id: chapterGuid,
                    SeriesId: ephemeralSeriesId,
                    SourceType: SourceType.Online,
                    ExternalId: mdCh.Id,
                    Title: mdCh.DisplayTitle,
                    VolumeName: mdCh.Volume,
                    VolumeNumber: null,
                    ChapterNumber: mdCh.SortOrderNumber,
                    SortKey: (i + 1).ToString("D5", CultureInfo.InvariantCulture),
                    StorageType: ChapterStorageType.Directory,
                    SourcePath: $"https://mangadex.org/chapter/{mdCh.Id}",
                    PageCount: Math.Max(1, mdCh.PageCount),
                    FileSizeBytes: 0,
                    FileModifiedAtUtc: mdCh.PublishAtUtc,
                    Summary: null,
                    Writer: manga.Author,
                    Penciller: manga.Artist,
                    Tags: null,
                    CreatedAtUtc: mdCh.PublishAtUtc,
                    UpdatedAtUtc: now);

                readerChapters.Add(chapter);
                chapterGuidToMdId[chapterGuid] = mdCh.Id;
                if (string.Equals(mdCh.Id, targetChapter.Id, StringComparison.OrdinalIgnoreCase))
                {
                    initialChapter = chapter;
                }
            }

            initialChapter ??= readerChapters[0];

            // Load Saved state, per-item Reader settings (Saved only), and existing chapter progress.
            bool isSaved = false;
            ReaderItemSettings? savedItemSettings = null;
            MangaDexReadingProgress? existingMdProgress = null;

            try
            {
                isSaved = await _mangaDexStorageRepository.IsMangaSavedAsync(manga.Id).ConfigureAwait(true);
                if (isSaved)
                {
                    savedItemSettings = await _readerSettingsRepository
                        .GetReaderItemSettingsAsync(ReaderItemSourceKind.MangaDexSavedManga, manga.Id)
                        .ConfigureAwait(true);
                }

                existingMdProgress = await _mangaDexStorageRepository
                    .GetChapterProgressAsync(manga.Id, initialChapter.ExternalId)
                    .ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                CrashLogger.LogException("MainWindowViewModel.LoadMangaDexReaderState", ex, $"MangaId={manga.Id}");
            }

            if (_disposed)
            {
                return;
            }

            ReadingProgress? existingProgress = existingMdProgress is null
                ? null
                : new ReadingProgress(
                    ChapterId: initialChapter.Id,
                    SeriesId: ephemeralSeriesId,
                    CurrentPageIndex: existingMdProgress.LastPageIndex,
                    TotalPages: existingMdProgress.TotalPages,
                    IsCompleted: existingMdProgress.IsCompleted,
                    ReadingMode: savedItemSettings?.ReadingMode ?? settings.DefaultReadingMode,
                    ReadingDirection: savedItemSettings?.ReadingDirection ?? settings.DefaultReadingDirection,
                    LastReadAtUtc: existingMdProgress.UpdatedAtUtc);

            int clampedStartPage = initialChapter.PageCount > 0
                ? Math.Clamp(initialPageIndex, 0, initialChapter.PageCount - 1)
                : Math.Max(0, initialPageIndex);

            _readerReturnToSeriesDetails = false;
            _readerReturnToPixivDetail = false;
            _readerReturnToMangaDexDetail = returnToMangaDexDetail;
            _themeService.SetDynamicOverride(null);

            // Progress persists for all read MangaDex chapters; per-item ReaderItemSettings and
            // LastReadState persist strictly for Saved MangaDex titles.
            ActiveReader = new ReaderViewModel(
                series: ephemeralSeries,
                chapters: readerChapters,
                initialChapter: initialChapter,
                initialPageIndex: clampedStartPage,
                existingProgress: existingProgress,
                mangaSource: onlineSource,
                pageDecoder: _pageDecoder,
                saveProgressAsync: async (progress, ct) =>
                {
                    if (!chapterGuidToMdId.TryGetValue(progress.ChapterId, out string? mdChapterId))
                    {
                        return;
                    }

                    await _mangaDexStorageRepository.UpsertReadingProgressAsync(
                        new MangaDexReadingProgress(
                            MangaId: manga.Id,
                            ChapterId: mdChapterId,
                            LastPageIndex: Math.Max(0, progress.CurrentPageIndex),
                            TotalPages: Math.Max(0, progress.TotalPages),
                            IsCompleted: progress.IsCompleted,
                            UpdatedAtUtc: progress.LastReadAtUtc),
                        ct).ConfigureAwait(false);

                    if (isSaved && progress.IsCompleted)
                    {
                        IReadOnlyDictionary<string, MangaDexReadingProgress> allProgress =
                            await _mangaDexStorageRepository.GetReadingProgressForMangaAsync(manga.Id, ct).ConfigureAwait(false);
                        int unread = MangaDexChapterDeduplicator.CountUnreadDeduplicatedChapters(
                            ascendingReadableChapters,
                            allProgress,
                            _settingsService.Current.MangaDexChapterLanguages);
                        await _mangaDexStorageRepository.UpdateSavedMangaUnreadCountAsync(manga.Id, unread, ct).ConfigureAwait(false);
                    }

                    _mangaDexSyncBus.NotifyReadingProgressChanged(manga.Id);
                },
                themeService: _themeService,
                settingsService: _settingsService,
                onExitRequested: ExitReaderAsync,
                onFullscreenRequested: requested => FullscreenRequested?.Invoke(this, requested),
                forwardPreloadNextPages: settings.MangaDexPreloadNextPages,
                initialItemSettings: savedItemSettings,
                persistenceSourceKind: isSaved ? ReaderItemSourceKind.MangaDexSavedManga : null,
                persistenceItemKey: isSaved ? manga.Id : null,
                saveItemSettingsAsync: isSaved ? _readerSettingsRepository.UpsertReaderItemSettingsAsync : null,
                lastReadSourceType: isSaved ? LastReadSourceType.MangaDex : null,
                lastReadItemKey: isSaved ? manga.Id : null,
                saveLastReadStateAsync: isSaved ? _readerSettingsRepository.UpsertLastReadStateAsync : null);

            ActiveReader.SyncFullscreenState(IsFullscreen);
            IsInReaderMode = true;

            if (settings.StartReadingInFullscreen && !IsFullscreen)
            {
                FullscreenRequested?.Invoke(this, true);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.OpenMangaDexOnlineReaderInternalAsync", ex, $"MangaId={manga.Id}");
        }
    }

    private void DisposeActiveSeriesDetails()
    {
        _activeSeriesDetails?.Dispose();
        _activeSeriesDetails = null;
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
