using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.Persistence;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Root ViewModel for the Desktop Shell (<see cref="MainWindow"/>), managing sidebar navigation,
/// Series Details Adaptive Dynamic Color, Immersive Reader lifecycle, fullscreen state, and live library sync.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    public const double ExpandedSidebarWidth = 204.0;
    public const double CollapsedSidebarWidth = 64.0;

    private readonly ThemeService _themeService;
    private readonly LibraryOrchestrator _orchestrator;
    private readonly AsyncCoverImageLoader _coverLoader;
    private readonly IMangaSource _mangaSource;
    private readonly SkiaPageDecoder _pageDecoder;
    private readonly IReadOnlyDictionary<NavSection, SectionViewModelBase> _sections;

    private CancellationTokenSource? _refreshCts;
    private SeriesDetailsViewModel? _activeSeriesDetails;
    private ReaderViewModel? _activeReader;
    private bool _readerReturnToSeriesDetails;
    private bool _disposed;

    [ObservableProperty]
    private NavSection _selectedSection = NavSection.Library;

    [ObservableProperty]
    private ObservableObject _currentContent;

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

    // TODO: Temporary glass & ambient tuner — remove once values are finalized.
    [ObservableProperty]
    private bool _isGlassTunerOpen;

    public MainWindowViewModel(
        ThemeService themeService,
        DefaultDatabasePathProvider databasePathProvider,
        LibraryOrchestrator orchestrator,
        IFolderPickerService folderPicker,
        AsyncCoverImageLoader coverLoader,
        IMangaSource mangaSource,
        SkiaPageDecoder pageDecoder,
        AppUpdateService updateService)
    {
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(databasePathProvider);
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(folderPicker);
        ArgumentNullException.ThrowIfNull(coverLoader);
        ArgumentNullException.ThrowIfNull(mangaSource);
        ArgumentNullException.ThrowIfNull(pageDecoder);
        ArgumentNullException.ThrowIfNull(updateService);

        _themeService = themeService;
        _orchestrator = orchestrator;
        _coverLoader = coverLoader;
        _mangaSource = mangaSource;
        _pageDecoder = pageDecoder;

        LibraryNavItem = new NavItemViewModel(NavSection.Library, "Library", MiharuIconKind.Books, new RelayCommand(() => SelectSection(NavSection.Library))) { IsSelected = true };
        ContinueReadingNavItem = new NavItemViewModel(NavSection.ContinueReading, "Continue Reading", MiharuIconKind.ClockCounterClockwise, new RelayCommand(() => SelectSection(NavSection.ContinueReading)));
        FavoritesNavItem = new NavItemViewModel(NavSection.Favorites, "Favorites", MiharuIconKind.Heart, new RelayCommand(() => SelectSection(NavSection.Favorites)));
        SettingsNavItem = new NavItemViewModel(NavSection.Settings, "Settings", MiharuIconKind.Gear, new RelayCommand(() => SelectSection(NavSection.Settings)));

        PrimaryNavItems = [LibraryNavItem, ContinueReadingNavItem, FavoritesNavItem];

        LibrarySection = new LibraryViewModel(orchestrator, folderPicker, coverLoader, themeService);
        ContinueReadingSection = new ContinueReadingViewModel(coverLoader, themeService, () => SelectSection(NavSection.Library));
        FavoritesSection = new FavoritesViewModel(orchestrator, coverLoader, themeService, () => SelectSection(NavSection.Library));
        SettingsSection = new SettingsSectionViewModel(themeService, databasePathProvider, orchestrator, folderPicker, updateService);
        GlassTuner = new GlassTunerViewModel(themeService, () => IsGlassTunerOpen = false);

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
    public SettingsSectionViewModel SettingsSection { get; }

    // TODO: Temporary glass & ambient tuner — remove once values are finalized.
    public GlassTunerViewModel GlassTuner { get; }

    public bool HasActiveReader => _activeReader is not null;

    public double SidebarWidth => IsSidebarCollapsed ? CollapsedSidebarWidth : ExpandedSidebarWidth;

    public MiharuIconKind ThemeToggleIcon => IsDarkTheme ? MiharuIconKind.Sun : MiharuIconKind.Moon;

    public string ThemeToggleTooltip => IsDarkTheme ? "Switch to Light mode" : "Switch to Dark mode";

    public MiharuIconKind MaximizeRestoreIcon => IsMaximized ? MiharuIconKind.Copy : MiharuIconKind.Square;

    public string MaximizeRestoreTooltip => IsMaximized ? "Restore" : "Maximize";

    partial void OnIsSidebarCollapsedChanged(bool value)
    {
        OnPropertyChanged(nameof(SidebarWidth));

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
        _activeReader?.SyncFullscreenState(isFullscreen);
    }

    /// <summary>
    /// Flushes reading progress and disposes the active reader session asynchronously.
    /// Safe to invoke from <see cref="MainWindow"/> close handling without blocking the UI thread.
    /// </summary>
    public async Task CloseActiveReaderAsync()
    {
        ReaderViewModel? reader = _activeReader;
        if (reader is null)
        {
            return;
        }

        _activeReader = null;
        await reader.DisposeAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private void SelectSection(NavSection section)
    {
        if (IsInReaderMode)
        {
            _ = ExitReaderToSectionAsync(section);
            return;
        }

        DisposeActiveSeriesDetails();
        _themeService.SetDynamicOverride(null);

        SelectedSection = section;
        CurrentContent = _sections[section];
        UpdateNavSelection(section);
    }

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

    [RelayCommand]
    private void ToggleTheme() => _themeService.ToggleLightDark();

    // TODO: Temporary glass & ambient tuner — remove once values are finalized.
    [RelayCommand]
    private void ToggleGlassTuner() => IsGlassTunerOpen = !IsGlassTunerOpen;

    public void NotifyDatabaseReady()
    {
        SettingsSection.UpdateDatabaseStatus("Ready (SQLite WAL mode active)");
        _ = RefreshLibrarySnapshotAsync();
    }

    public void NotifyDatabaseError(string message) =>
        SettingsSection.UpdateDatabaseStatus($"Initialization error: {message}");

    /// <summary>
    /// Reloads a unified <see cref="LibrarySnapshot"/> off the UI thread and pushes it to all sections.
    /// </summary>
    public async Task RefreshLibrarySnapshotAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancellationTokenSource? previous = Interlocked.Exchange(ref _refreshCts, new CancellationTokenSource());
        previous?.Cancel();
        previous?.Dispose();

        CancellationToken ct = _refreshCts?.Token ?? CancellationToken.None;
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
                SettingsSection.ApplySnapshot(snapshot);
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer refresh or shutdown.
        }
        catch (Exception ex)
        {
            Dispatcher.UIThread.Post(() =>
                SettingsSection.UpdateDatabaseStatus($"Library load error: {ex.Message}"));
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

        CancellationTokenSource? cts = Interlocked.Exchange(ref _refreshCts, null);
        cts?.Cancel();
        cts?.Dispose();

        if (_activeReader is not null)
        {
            _ = _activeReader.DisposeAsync();
            _activeReader = null;
        }

        DisposeActiveSeriesDetails();
        _themeService.SetDynamicOverride(null);

        LibrarySection.Dispose();
        ContinueReadingSection.Dispose();
        FavoritesSection.Dispose();
        SettingsSection.Dispose();
        GlassTuner.Dispose();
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
            OpenReaderFromSeriesDetails);

        SelectedSection = returnSection;
        UpdateNavSelection(returnSection);
        _themeService.SetDynamicOverride(series.DominantColorHex);
        CurrentContent = _activeSeriesDetails;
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

    private async Task OpenReaderInternalAsync(
        Series series,
        IReadOnlyList<Chapter> orderedChapters,
        Chapter targetChapter,
        int startPageIndex,
        ReadingProgress? existingProgress,
        bool returnToSeriesDetails)
    {
        await CloseActiveReaderAsync().ConfigureAwait(true);
        if (_disposed)
        {
            return;
        }

        _readerReturnToSeriesDetails = returnToSeriesDetails;
        _themeService.SetDynamicOverride(null);

        _activeReader = new ReaderViewModel(
            series,
            orderedChapters,
            targetChapter,
            startPageIndex,
            existingProgress,
            _mangaSource,
            _pageDecoder,
            _orchestrator,
            _themeService,
            ExitReaderAsync,
            requested => FullscreenRequested?.Invoke(this, requested));

        _activeReader.SyncFullscreenState(IsFullscreen);
        IsInReaderMode = true;
        CurrentContent = _activeReader;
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
    }

    private void UpdateNavSelection(NavSection section)
    {
        foreach (NavItemViewModel item in PrimaryNavItems)
        {
            item.IsSelected = item.Section == section;
        }

        SettingsNavItem.IsSelected = SettingsNavItem.Section == section;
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
