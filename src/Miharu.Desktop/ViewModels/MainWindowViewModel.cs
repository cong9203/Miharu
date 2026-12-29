using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Imaging;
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

    private readonly AppSettingsService _settingsService;
    private readonly ThemeService _themeService;
    private readonly LibraryOrchestrator _orchestrator;
    private readonly AsyncCoverImageLoader _coverLoader;
    private readonly IMangaSource _mangaSource;
    private readonly SkiaPageDecoder _pageDecoder;
    private readonly AppUpdateService _updateService;
    private readonly SettingsViewModel _settingsViewModel;
    private readonly IPixivStorageRepository _pixivStorage;
    private readonly IPixivAuthService _pixivAuthService;
    private readonly IPixivApiClient _pixivApiClient;
    private readonly IPixivImageClient _pixivImageClient;
    private readonly PixivRemoteImageLoader _pixivImageLoader;
    private readonly PixivDataSyncBus _pixivSyncBus;
    private readonly IReadOnlyDictionary<NavSection, SectionViewModelBase> _sections;
    private readonly Stack<ObservableObject> _pixivDetailStack = new();

    private CancellationTokenSource? _refreshCts;
    private SeriesDetailsViewModel? _activeSeriesDetails;
    private ObservableObject? _activePixivDetail;
    private NavSection _lastPixivSection = NavSection.PixivSaved;
    private Series? _metadataFilterReturnSeries;
    private NavSection _metadataFilterReturnSection = NavSection.Library;
    private bool _readerReturnToSeriesDetails;
    private bool _readerReturnToPixivDetail;
    private bool _startupTasksTriggered;
    private bool _disposed;
    private Guid? _editingShelfId;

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
    private double _settingsModalWidth = 826.0;

    [ObservableProperty]
    private double _settingsModalHeight = 518.0;

    // Collapsible Pixiv Sidebar Group & Top Card Search State
    [ObservableProperty]
    private bool _isPixivGroupExpanded;

    [ObservableProperty]
    private string _pixivSearchQuery = string.Empty;

    [ObservableProperty]
    private SettingsOptionItem<PixivSearchScope> _selectedPixivSearchScope;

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
        IPixivStorageRepository pixivStorage,
        IPixivAuthService pixivAuthService,
        IPixivApiClient pixivApiClient,
        IPixivImageClient pixivImageClient,
        PixivRemoteImageLoader pixivImageLoader,
        PixivDataSyncBus pixivSyncBus)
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
        ArgumentNullException.ThrowIfNull(pixivStorage);
        ArgumentNullException.ThrowIfNull(pixivAuthService);
        ArgumentNullException.ThrowIfNull(pixivApiClient);
        ArgumentNullException.ThrowIfNull(pixivImageClient);
        ArgumentNullException.ThrowIfNull(pixivImageLoader);
        ArgumentNullException.ThrowIfNull(pixivSyncBus);

        _settingsService = settingsService;
        _themeService = themeService;
        _orchestrator = orchestrator;
        _coverLoader = coverLoader;
        _mangaSource = mangaSource;
        _pageDecoder = pageDecoder;
        _updateService = updateService;
        _settingsViewModel = settingsViewModel;
        _pixivStorage = pixivStorage;
        _pixivAuthService = pixivAuthService;
        _pixivApiClient = pixivApiClient;
        _pixivImageClient = pixivImageClient;
        _pixivImageLoader = pixivImageLoader;
        _pixivSyncBus = pixivSyncBus;

        LibraryNavItem = new NavItemViewModel(NavSection.Library, "Library", MiharuIconKind.Books, new RelayCommand(() => SelectSection(NavSection.Library))) { IsSelected = true };
        ContinueReadingNavItem = new NavItemViewModel(NavSection.ContinueReading, "Continue Reading", MiharuIconKind.ClockCounterClockwise, new RelayCommand(() => SelectSection(NavSection.ContinueReading)));
        FavoritesNavItem = new NavItemViewModel(NavSection.Favorites, "Favorites", MiharuIconKind.Heart, new RelayCommand(() => SelectSection(NavSection.Favorites)));
        SettingsNavItem = new NavItemViewModel(NavSection.Settings, "Settings", MiharuIconKind.GearSix, new RelayCommand(OpenSettings));

        PixivSavedNavItem = new NavItemViewModel(NavSection.PixivSaved, "Saved", MiharuIconKind.BookmarkSimple, new RelayCommand(() => SelectSection(NavSection.PixivSaved)));
        PixivFollowingNavItem = new NavItemViewModel(NavSection.PixivFollowing, "Following Artist", MiharuIconKind.Users, new RelayCommand(() => SelectSection(NavSection.PixivFollowing)));
        PixivFavoriteTagsNavItem = new NavItemViewModel(NavSection.PixivFavoriteTags, "Favorite Tag", MiharuIconKind.Tag, new RelayCommand(() => SelectSection(NavSection.PixivFavoriteTags)));
        PixivRankingsNavItem = new NavItemViewModel(NavSection.PixivRankings, "Rankings", MiharuIconKind.ChartBar, new RelayCommand(() => SelectSection(NavSection.PixivRankings)));

        PrimaryNavItems = [LibraryNavItem, ContinueReadingNavItem, FavoritesNavItem];
        PixivSubNavItems = [PixivSavedNavItem, PixivFollowingNavItem, PixivFavoriteTagsNavItem, PixivRankingsNavItem];

        PixivSearchScopeOptions =
        [
            new SettingsOptionItem<PixivSearchScope>(PixivSearchScope.Tags, "Tags"),
            new SettingsOptionItem<PixivSearchScope>(PixivSearchScope.Title, "Title"),
            new SettingsOptionItem<PixivSearchScope>(PixivSearchScope.Artist, "Artist")
        ];
        _selectedPixivSearchScope = PixivSearchScopeOptions[0];

        LibrarySection = new LibraryViewModel(orchestrator, folderPicker, coverLoader, themeService, settingsService);
        ContinueReadingSection = new ContinueReadingViewModel(coverLoader, themeService, () => SelectSection(NavSection.Library));
        FavoritesSection = new FavoritesViewModel(orchestrator, coverLoader, themeService, () => SelectSection(NavSection.Library));
        SettingsSection = settingsViewModel;

        PixivSavedSection = new PixivSavedViewModel(
            pixivStorage, pixivApiClient, pixivAuthService, pixivImageLoader, themeService, pixivSyncBus,
            OpenPixivArtworkDetail, OpenPixivArtistProfile, OpenPixivSettings);
        PixivFollowingSection = new PixivFollowingViewModel(
            pixivApiClient, pixivAuthService, pixivStorage, pixivImageLoader, themeService, pixivSyncBus,
            OpenPixivArtworkDetail, OpenPixivSettings);
        PixivFavoriteTagsSection = new PixivFavoriteTagsViewModel(
            pixivStorage, pixivApiClient, pixivAuthService, pixivImageLoader, themeService, pixivSyncBus,
            OpenPixivArtworkDetail, OpenPixivSettings);
        PixivRankingsSection = new PixivRankingsViewModel(
            pixivApiClient, pixivAuthService, pixivStorage, pixivImageLoader, themeService, pixivSyncBus,
            OpenPixivArtworkDetail, OpenPixivSettings);
        PixivSearchSection = new PixivSearchViewModel(
            pixivApiClient, pixivAuthService, pixivStorage, pixivImageLoader, themeService, pixivSyncBus,
            OpenPixivArtworkDetail, OpenPixivArtistProfile, OpenPixivSettings);

        _sections = new Dictionary<NavSection, SectionViewModelBase>
        {
            [NavSection.Library] = LibrarySection,
            [NavSection.ContinueReading] = ContinueReadingSection,
            [NavSection.Favorites] = FavoritesSection,
            [NavSection.Settings] = SettingsSection,
            [NavSection.PixivSaved] = PixivSavedSection,
            [NavSection.PixivFollowing] = PixivFollowingSection,
            [NavSection.PixivFavoriteTags] = PixivFavoriteTagsSection,
            [NavSection.PixivRankings] = PixivRankingsSection,
            [NavSection.PixivSearch] = PixivSearchSection
        };

        _currentContent = _sections[NavSection.Library];

        LibrarySection.SeriesOpenRequested += OnLibrarySeriesOpenRequested;
        FavoritesSection.SeriesOpenRequested += OnFavoritesSeriesOpenRequested;
        ContinueReadingSection.ResumeRequested += OnContinueReadingResumeRequested;
        _settingsViewModel.CloseRequested += OnSettingsCloseRequested;

        SyncThemeProperties();
        _themeService.ThemeChanged += OnThemeChanged;
        _orchestrator.LibraryDataChanged += OnLibraryDataChanged;
    }

    public event EventHandler<bool>? FullscreenRequested;

    public NavItemViewModel LibraryNavItem { get; }
    public NavItemViewModel ContinueReadingNavItem { get; }
    public NavItemViewModel FavoritesNavItem { get; }
    public NavItemViewModel SettingsNavItem { get; }

    public NavItemViewModel PixivSavedNavItem { get; }
    public NavItemViewModel PixivFollowingNavItem { get; }
    public NavItemViewModel PixivFavoriteTagsNavItem { get; }
    public NavItemViewModel PixivRankingsNavItem { get; }

    public IReadOnlyList<NavItemViewModel> PrimaryNavItems { get; }
    public ObservableCollection<ShelfNavItemViewModel> CustomShelves { get; } = [];
    public IReadOnlyList<NavItemViewModel> PixivSubNavItems { get; }
    public IReadOnlyList<SettingsOptionItem<PixivSearchScope>> PixivSearchScopeOptions { get; }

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

    public string AppVersionLabel => _updateService.CurrentVersionLabel;

    public bool HasActiveReader => ActiveReader is not null;

    public bool IsViewingSeriesDetails => !IsInReaderMode && CurrentContent is SeriesDetailsViewModel;

    public SeriesDetailsViewModel? ActiveSeriesDetails => CurrentContent as SeriesDetailsViewModel;

    public bool IsViewingPixivDetail => !IsInReaderMode && (CurrentContent is PixivArtworkDetailViewModel or PixivArtistProfileViewModel);

    public ObservableObject? ActivePixivDetail => IsViewingPixivDetail ? CurrentContent : null;

    public bool IsLibraryTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, LibrarySection);

    public bool IsFavoritesTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, FavoritesSection);

    public bool IsContinueReadingTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, ContinueReadingSection);

    public bool IsPixivSavedTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, PixivSavedSection);

    public bool IsPixivFollowingTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, PixivFollowingSection);

    public bool IsPixivFavoriteTagsTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, PixivFavoriteTagsSection);

    public bool IsPixivRankingsTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, PixivRankingsSection);

    public bool IsPixivSearchTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, PixivSearchSection);

    public bool IsOnPixivBrowseSection =>
        IsPixivSavedTabActive
        || IsPixivFollowingTabActive
        || IsPixivFavoriteTagsTabActive
        || IsPixivRankingsTabActive
        || IsPixivSearchTabActive;

    public bool IsPixivGroupActive => IsOnPixivBrowseSection || IsViewingPixivDetail;

    public MiharuIconKind PixivGroupChevronIcon => IsPixivGroupExpanded ? MiharuIconKind.CaretDown : MiharuIconKind.CaretRight;

    public bool HasPixivSearchQuery => !string.IsNullOrWhiteSpace(PixivSearchQuery);

    public bool IsTopCardVisible => !IsInReaderMode && !IsViewingSeriesDetails && !IsViewingPixivDetail;

    public Thickness TopCardOuterMargin => IsSidebarCollapsed
        ? new Thickness(80, 8, 8, 0)
        : new Thickness(220, 8, 8, 0);

    public bool IsShowingLibraryTopControls => !IsInReaderMode && ReferenceEquals(CurrentContent, LibrarySection);

    public bool IsShowingPixivTopControls => !IsInReaderMode && IsOnPixivBrowseSection;

    public double SidebarWidth => IsSidebarCollapsed ? CollapsedSidebarWidth : ExpandedSidebarWidth;

    public MiharuIconKind ThemeToggleIcon => IsDarkTheme ? MiharuIconKind.Sun : MiharuIconKind.Moon;

    public string ThemeToggleTooltip => IsDarkTheme ? "Switch to Light mode" : "Switch to Dark mode";

    public MiharuIconKind MaximizeRestoreIcon => IsMaximized ? MiharuIconKind.Copy : MiharuIconKind.Square;

    public string MaximizeRestoreTooltip => IsMaximized ? "Restore" : "Maximize";

    partial void OnCurrentContentChanged(ObservableObject value)
    {
        NotifyContentVisibilityProperties();
    }

    partial void OnIsInReaderModeChanged(bool value)
    {
        NotifyContentVisibilityProperties();
    }

    partial void OnIsPixivGroupExpandedChanged(bool value) => OnPropertyChanged(nameof(PixivGroupChevronIcon));

    partial void OnPixivSearchQueryChanged(string value) => OnPropertyChanged(nameof(HasPixivSearchQuery));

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
        OnPropertyChanged(nameof(IsViewingSeriesDetails));
        OnPropertyChanged(nameof(ActiveSeriesDetails));
        OnPropertyChanged(nameof(IsViewingPixivDetail));
        OnPropertyChanged(nameof(ActivePixivDetail));
        OnPropertyChanged(nameof(IsLibraryTabActive));
        OnPropertyChanged(nameof(IsFavoritesTabActive));
        OnPropertyChanged(nameof(IsContinueReadingTabActive));
        OnPropertyChanged(nameof(IsPixivSavedTabActive));
        OnPropertyChanged(nameof(IsPixivFollowingTabActive));
        OnPropertyChanged(nameof(IsPixivFavoriteTagsTabActive));
        OnPropertyChanged(nameof(IsPixivRankingsTabActive));
        OnPropertyChanged(nameof(IsPixivSearchTabActive));
        OnPropertyChanged(nameof(IsOnPixivBrowseSection));
        OnPropertyChanged(nameof(IsPixivGroupActive));
        OnPropertyChanged(nameof(IsTopCardVisible));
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

        foreach (NavItemViewModel item in PixivSubNavItems)
        {
            item.IsExpanded = expanded;
        }

        SettingsNavItem.IsExpanded = expanded;
    }

    partial void OnIsDarkThemeChanged(bool value)
    {
        OnPropertyChanged(nameof(ThemeToggleIcon));
        OnPropertyChanged(nameof(ThemeToggleTooltip));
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
    /// Updates the centered floating Settings modal dimensions to ~70% of the host window bounds,
    /// clamped within comfortable min/max limits (<c>660×460</c>–<c>1120×820</c>).
    /// </summary>
    public void UpdateSettingsModalBounds(double windowWidth, double windowHeight)
    {
        if (!double.IsFinite(windowWidth) || !double.IsFinite(windowHeight) || windowWidth <= 0 || windowHeight <= 0)
        {
            return;
        }

        double maxAvailableWidth = Math.Max(320.0, windowWidth - 48.0);
        double maxAvailableHeight = Math.Max(280.0, windowHeight - 48.0);

        double targetWidth = Math.Clamp(windowWidth * 0.70, 660.0, 1120.0);
        double targetHeight = Math.Clamp(windowHeight * 0.70, 460.0, 820.0);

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

        IsSettingsOpen = false;
    }

    private void OnSettingsCloseRequested(object? sender, EventArgs e) => CloseSettings();

    [RelayCommand]
    private void TogglePixivGroupOrNavigate()
    {
        if (IsSidebarCollapsed)
        {
            SelectSection(_lastPixivSection);
            return;
        }

        IsPixivGroupExpanded = !IsPixivGroupExpanded;
    }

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

        PixivSearchScope scope = SelectedPixivSearchScope?.Value ?? PixivSearchScope.Tags;
        NavigateToPixivSearch(query, scope);
    }

    [RelayCommand]
    private void ClearPixivSearch() => PixivSearchQuery = string.Empty;

    private void OpenPixivSettings()
    {
        if (IsInReaderMode)
        {
            return;
        }

        SettingsSection.OpenCategory(SettingsCategory.Pixiv);
        IsSettingsOpen = true;
    }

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
        ActiveShelfId = null;
        LibrarySection.ClearShelfSelection();
        _metadataFilterReturnSeries = null;
        LibrarySection.ClearMetadataFilterSilent();
        DisposeActiveSeriesDetails();
        ClearPixivDetailStack();
        _themeService.SetDynamicOverride(null);

        if (IsPixivSubSection(section))
        {
            _lastPixivSection = section;
            if (!IsSidebarCollapsed)
            {
                IsPixivGroupExpanded = true;
            }
        }

        SelectedSection = section;
        CurrentContent = _sections[section];
        UpdateNavSelection(section);
        ActivatePixivSectionIfNeeded(section);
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
                await _orchestrator.RenameShelfAsync(renameId, trimmed).ConfigureAwait(true);
            }
            else
            {
                if (!CanAddShelf)
                {
                    ShelfDialogError = $"You can create at most {Shelf.MaxCustomShelves} custom shelves.";
                    return;
                }

                await _orchestrator.CreateShelfAsync(trimmed).ConfigureAwait(true);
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
        ShelfDialogTitle = "Rename Shelf";
        ShelfDialogConfirmLabel = "Save";
        ShelfNameInput = shelf.Name;
        ShelfDialogError = null;
        IsShelfDialogOpen = true;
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

    [RelayCommand]
    private void ToggleTheme()
    {
        _themeService.ToggleLightDark();
        _settingsService.Update(s => s with { ThemeMode = _themeService.Preference });
    }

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
        _orchestrator.LibraryDataChanged -= OnLibraryDataChanged;
        LibrarySection.SeriesOpenRequested -= OnLibrarySeriesOpenRequested;
        FavoritesSection.SeriesOpenRequested -= OnFavoritesSeriesOpenRequested;
        ContinueReadingSection.ResumeRequested -= OnContinueReadingResumeRequested;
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
        _themeService.SetDynamicOverride(null);

        LibrarySection.Dispose();
        ContinueReadingSection.Dispose();
        FavoritesSection.Dispose();
        PixivSavedSection.Dispose();
        PixivFollowingSection.Dispose();
        PixivFavoriteTagsSection.Dispose();
        PixivRankingsSection.Dispose();
        PixivSearchSection.Dispose();
    }

    private async Task RefreshLibrarySnapshotAndRunStartupTasksAsync()
    {
        await RefreshLibrarySnapshotAsync().ConfigureAwait(false);

        if (_disposed || _startupTasksTriggered)
        {
            return;
        }

        _startupTasksTriggered = true;
        AppSettings settings = _settingsService.Current;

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

    private void OnContinueReadingResumeRequested(object? sender, ContinueReadingItem item) =>
        _ = OpenReaderFromContinueReadingAsync(item);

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
            backLabelOverride);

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
            _themeService.SetDynamicOverride(null);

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
                requested => FullscreenRequested?.Invoke(this, requested));

            ActiveReader.SyncFullscreenState(IsFullscreen);
            IsInReaderMode = true;
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.OpenReaderInternalAsync", ex, $"SeriesId={series.Id}");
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

            if (IsPixivSubSection(section))
            {
                _lastPixivSection = section;
                if (!IsSidebarCollapsed)
                {
                    IsPixivGroupExpanded = true;
                }
            }

            SelectedSection = section;
            UpdateNavSelection(section);
            CurrentContent = _sections[section];
            ActivatePixivSectionIfNeeded(section);
            if (section == NavSection.Settings)
            {
                SettingsSection.OnActivated();
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.ExitReaderToSectionAsync", ex);
        }
    }

    private static bool IsPixivSubSection(NavSection section) =>
        section is NavSection.PixivSaved or NavSection.PixivFollowing or NavSection.PixivFavoriteTags or NavSection.PixivRankings;

    private void ActivatePixivSectionIfNeeded(NavSection section)
    {
        switch (section)
        {
            case NavSection.PixivSaved:
                PixivSavedSection.OnActivated();
                break;
            case NavSection.PixivFollowing:
                PixivFollowingSection.OnActivated();
                break;
            case NavSection.PixivFavoriteTags:
                PixivFavoriteTagsSection.OnActivated();
                break;
            case NavSection.PixivRankings:
                PixivRankingsSection.OnActivated();
                break;
        }
    }

    private void NavigateToPixivSearch(string query, PixivSearchScope scope)
    {
        IsSettingsOpen = false;
        DisposeActiveSeriesDetails();
        ClearPixivDetailStack();
        _themeService.SetDynamicOverride(null);

        SelectedSection = NavSection.PixivSearch;
        CurrentContent = PixivSearchSection;
        UpdateNavSelection(NavSection.PixivSearch);
        _ = PixivSearchSection.ExecuteSearchAsync(query, scope);
    }

    private void SearchPixivByTag(string tagName)
    {
        PixivSearchQuery = tagName;
        SelectedPixivSearchScope = PixivSearchScopeOptions[0];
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
            : _lastPixivSection;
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

        return SelectedSection switch
        {
            NavSection.PixivSaved => "Back to Saved",
            NavSection.PixivFollowing => "Back to Following",
            NavSection.PixivFavoriteTags => "Back to Favorite Tag",
            NavSection.PixivRankings => "Back to Rankings",
            NavSection.PixivSearch => "Back to Search",
            _ => "Back"
        };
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
        _ = OpenPixivOnlineReaderInternalAsync(artwork);
    }

    private async Task OpenPixivOnlineReaderInternalAsync(PixivArtwork artwork)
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
            _readerReturnToPixivDetail = true;
            _themeService.SetDynamicOverride(null);

            ActiveReader = new ReaderViewModel(
                series: ephemeralSeries,
                chapters: [ephemeralChapter],
                initialChapter: ephemeralChapter,
                initialPageIndex: 0,
                existingProgress: null,
                mangaSource: onlineSource,
                pageDecoder: _pageDecoder,
                saveProgressAsync: null,
                themeService: _themeService,
                settingsService: _settingsService,
                onExitRequested: ExitReaderAsync,
                onFullscreenRequested: requested => FullscreenRequested?.Invoke(this, requested),
                forwardPreloadNextPages: settings.PixivPreloadNextPages);

            ActiveReader.SyncFullscreenState(IsFullscreen);
            IsInReaderMode = true;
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

        foreach (NavItemViewModel item in PixivSubNavItems)
        {
            item.IsSelected = item.Section == section;
        }

        SettingsNavItem.IsSelected = section == NavSection.Settings;
    }

    private void DisposeActiveSeriesDetails()
    {
        _activeSeriesDetails?.Dispose();
        _activeSeriesDetails = null;
    }

    private void OnThemeChanged(object? sender, EventArgs e) => SyncThemeProperties();

    private void OnLibraryDataChanged(object? sender, EventArgs e) => _ = RefreshLibrarySnapshotAsync();

    private void SyncThemeProperties()
    {
        IsDarkTheme = _themeService.IsDarkTheme;
        IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;
    }
}
