using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Imaging;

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
    private readonly IReadOnlyDictionary<NavSection, SectionViewModelBase> _sections;

    private CancellationTokenSource? _refreshCts;
    private SeriesDetailsViewModel? _activeSeriesDetails;
    private Series? _metadataFilterReturnSeries;
    private NavSection _metadataFilterReturnSection = NavSection.Library;
    private bool _readerReturnToSeriesDetails;
    private bool _startupTasksTriggered;
    private bool _disposed;

    [ObservableProperty]
    private NavSection _selectedSection = NavSection.Library;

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

    public MainWindowViewModel(
        AppSettingsService settingsService,
        ThemeService themeService,
        LibraryOrchestrator orchestrator,
        IFolderPickerService folderPicker,
        AsyncCoverImageLoader coverLoader,
        IMangaSource mangaSource,
        SkiaPageDecoder pageDecoder,
        AppUpdateService updateService,
        SettingsViewModel settingsViewModel)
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

        _settingsService = settingsService;
        _themeService = themeService;
        _orchestrator = orchestrator;
        _coverLoader = coverLoader;
        _mangaSource = mangaSource;
        _pageDecoder = pageDecoder;
        _updateService = updateService;
        _settingsViewModel = settingsViewModel;

        LibraryNavItem = new NavItemViewModel(NavSection.Library, "Library", MiharuIconKind.Books, new RelayCommand(() => SelectSection(NavSection.Library))) { IsSelected = true };
        ContinueReadingNavItem = new NavItemViewModel(NavSection.ContinueReading, "Continue Reading", MiharuIconKind.ClockCounterClockwise, new RelayCommand(() => SelectSection(NavSection.ContinueReading)));
        FavoritesNavItem = new NavItemViewModel(NavSection.Favorites, "Favorites", MiharuIconKind.Heart, new RelayCommand(() => SelectSection(NavSection.Favorites)));
        SettingsNavItem = new NavItemViewModel(NavSection.Settings, "Settings", MiharuIconKind.Gear, new RelayCommand(OpenSettings));

        PrimaryNavItems = [LibraryNavItem, ContinueReadingNavItem, FavoritesNavItem];

        LibrarySection = new LibraryViewModel(orchestrator, folderPicker, coverLoader, themeService, settingsService);
        ContinueReadingSection = new ContinueReadingViewModel(coverLoader, themeService, () => SelectSection(NavSection.Library));
        FavoritesSection = new FavoritesViewModel(orchestrator, coverLoader, themeService, () => SelectSection(NavSection.Library));
        SettingsSection = settingsViewModel;

        _sections = new Dictionary<NavSection, SectionViewModelBase>
        {
            [NavSection.Library] = LibrarySection,
            [NavSection.ContinueReading] = ContinueReadingSection,
            [NavSection.Favorites] = FavoritesSection,
            [NavSection.Settings] = SettingsSection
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

    public IReadOnlyList<NavItemViewModel> PrimaryNavItems { get; }

    public LibraryViewModel LibrarySection { get; }
    public ContinueReadingViewModel ContinueReadingSection { get; }
    public FavoritesViewModel FavoritesSection { get; }
    public SettingsViewModel SettingsSection { get; }

    public string AppVersionLabel => _updateService.CurrentVersionLabel;

    public bool HasActiveReader => ActiveReader is not null;

    public bool IsViewingSeriesDetails => !IsInReaderMode && CurrentContent is SeriesDetailsViewModel;

    public SeriesDetailsViewModel? ActiveSeriesDetails => CurrentContent as SeriesDetailsViewModel;

    public bool IsLibraryTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, LibrarySection);

    public bool IsFavoritesTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, FavoritesSection);

    public bool IsContinueReadingTabActive => !IsInReaderMode && ReferenceEquals(CurrentContent, ContinueReadingSection);

    public bool IsTopCardVisible => !IsInReaderMode && !IsViewingSeriesDetails;

    public Thickness TopCardOuterMargin => IsSidebarCollapsed
        ? new Thickness(80, 8, 8, 0)
        : new Thickness(220, 8, 8, 0);

    public bool IsShowingLibraryTopControls => !IsInReaderMode && ReferenceEquals(CurrentContent, LibrarySection);

    public double SidebarWidth => IsSidebarCollapsed ? CollapsedSidebarWidth : ExpandedSidebarWidth;

    public MiharuIconKind ThemeToggleIcon => IsDarkTheme ? MiharuIconKind.Sun : MiharuIconKind.Moon;

    public string ThemeToggleTooltip => IsDarkTheme ? "Switch to Light mode" : "Switch to Dark mode";

    public MiharuIconKind MaximizeRestoreIcon => IsMaximized ? MiharuIconKind.Copy : MiharuIconKind.Square;

    public string MaximizeRestoreTooltip => IsMaximized ? "Restore" : "Maximize";

    partial void OnCurrentContentChanged(ObservableObject value)
    {
        OnPropertyChanged(nameof(IsShowingLibraryTopControls));
        OnPropertyChanged(nameof(IsViewingSeriesDetails));
        OnPropertyChanged(nameof(ActiveSeriesDetails));
        OnPropertyChanged(nameof(IsLibraryTabActive));
        OnPropertyChanged(nameof(IsFavoritesTabActive));
        OnPropertyChanged(nameof(IsContinueReadingTabActive));
        OnPropertyChanged(nameof(IsTopCardVisible));
    }

    partial void OnIsInReaderModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsShowingLibraryTopControls));
        OnPropertyChanged(nameof(IsViewingSeriesDetails));
        OnPropertyChanged(nameof(ActiveSeriesDetails));
        OnPropertyChanged(nameof(IsLibraryTabActive));
        OnPropertyChanged(nameof(IsFavoritesTabActive));
        OnPropertyChanged(nameof(IsContinueReadingTabActive));
        OnPropertyChanged(nameof(IsTopCardVisible));
    }

    partial void OnIsSettingsOpenChanged(bool value)
    {
        SettingsNavItem.IsSelected = value;
        SettingsSection.IsModalOpen = value;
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
        SettingsSection.OnActivated();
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

        IsSettingsOpen = false;
    }

    private void OnSettingsCloseRequested(object? sender, EventArgs e) => CloseSettings();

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
        _metadataFilterReturnSeries = null;
        LibrarySection.ClearMetadataFilterSilent();
        DisposeActiveSeriesDetails();
        _themeService.SetDynamicOverride(null);

        SelectedSection = section;
        CurrentContent = _sections[section];
        UpdateNavSelection(section);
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
        _themeService.SetDynamicOverride(null);

        LibrarySection.Dispose();
        ContinueReadingSection.Dispose();
        FavoritesSection.Dispose();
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

    private void OnLibrarySeriesOpenRequested(object? sender, Series series) =>
        OpenSeriesDetails(series, NavSection.Library);

    private void OnFavoritesSeriesOpenRequested(object? sender, Series series) =>
        OpenSeriesDetails(series, NavSection.Favorites);

    private void OnContinueReadingResumeRequested(object? sender, ContinueReadingItem item) =>
        _ = OpenReaderFromContinueReadingAsync(item);

    private void OpenSeriesDetails(Series series, NavSection returnSection)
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
            OpenMetadataFilterFromSeriesDetails);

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
            _themeService.SetDynamicOverride(null);

            SelectedSection = section;
            UpdateNavSelection(section);
            CurrentContent = _sections[section];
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
