using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Persistence;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Root ViewModel for the Desktop Shell (<see cref="MainWindow"/>), managing sidebar navigation,
/// collapsible floating glass rail state, theme polarity, startup initialization, and live library sync.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    public const double ExpandedSidebarWidth = 228.0;
    public const double CollapsedSidebarWidth = 64.0;

    private readonly ThemeService _themeService;
    private readonly LibraryOrchestrator _orchestrator;
    private readonly IReadOnlyDictionary<NavSection, SectionViewModelBase> _sections;
    private CancellationTokenSource? _refreshCts;
    private bool _disposed;

    [ObservableProperty]
    private NavSection _selectedSection = NavSection.Library;

    [ObservableProperty]
    private SectionViewModelBase _currentSection;

    [ObservableProperty]
    private bool _isSidebarCollapsed;

    [ObservableProperty]
    private bool _isDarkTheme;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    [ObservableProperty]
    private bool _isMaximized;

    public MainWindowViewModel(
        ThemeService themeService,
        DefaultDatabasePathProvider databasePathProvider,
        LibraryOrchestrator orchestrator,
        IFolderPickerService folderPicker,
        AsyncCoverImageLoader coverLoader)
    {
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(databasePathProvider);
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(folderPicker);
        ArgumentNullException.ThrowIfNull(coverLoader);

        _themeService = themeService;
        _orchestrator = orchestrator;

        LibraryNavItem = new NavItemViewModel(NavSection.Library, "Library", MiharuIconKind.Books, new RelayCommand(() => SelectSection(NavSection.Library))) { IsSelected = true };
        ContinueReadingNavItem = new NavItemViewModel(NavSection.ContinueReading, "Continue Reading", MiharuIconKind.ClockCounterClockwise, new RelayCommand(() => SelectSection(NavSection.ContinueReading)));
        FavoritesNavItem = new NavItemViewModel(NavSection.Favorites, "Favorites", MiharuIconKind.Heart, new RelayCommand(() => SelectSection(NavSection.Favorites)));
        SettingsNavItem = new NavItemViewModel(NavSection.Settings, "Settings", MiharuIconKind.Gear, new RelayCommand(() => SelectSection(NavSection.Settings)));

        PrimaryNavItems = [LibraryNavItem, ContinueReadingNavItem, FavoritesNavItem];

        LibrarySection = new LibraryViewModel(orchestrator, folderPicker, coverLoader, themeService);
        ContinueReadingSection = new ContinueReadingViewModel(coverLoader, () => SelectSection(NavSection.Library));
        FavoritesSection = new FavoritesViewModel(orchestrator, coverLoader, () => SelectSection(NavSection.Library));
        SettingsSection = new SettingsSectionViewModel(themeService, databasePathProvider, orchestrator, folderPicker);
        // TODO: Temporary glass tuner — remove once values are finalized.
        GlassTuner = new GlassTunerViewModel(themeService);

        _sections = new Dictionary<NavSection, SectionViewModelBase>
        {
            [NavSection.Library] = LibrarySection,
            [NavSection.ContinueReading] = ContinueReadingSection,
            [NavSection.Favorites] = FavoritesSection,
            [NavSection.Settings] = SettingsSection
        };

        _currentSection = _sections[NavSection.Library];

        SyncThemeProperties();
        _themeService.ThemeChanged += OnThemeChanged;
        _orchestrator.LibraryDataChanged += OnLibraryDataChanged;
    }

    public NavItemViewModel LibraryNavItem { get; }
    public NavItemViewModel ContinueReadingNavItem { get; }
    public NavItemViewModel FavoritesNavItem { get; }
    public NavItemViewModel SettingsNavItem { get; }

    public IReadOnlyList<NavItemViewModel> PrimaryNavItems { get; }

    public LibraryViewModel LibrarySection { get; }
    public ContinueReadingViewModel ContinueReadingSection { get; }
    public FavoritesViewModel FavoritesSection { get; }
    public SettingsSectionViewModel SettingsSection { get; }

    // TODO: Temporary glass tuner — remove once values are finalized.
    public GlassTunerViewModel GlassTuner { get; }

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

    [RelayCommand]
    private void SelectSection(NavSection section)
    {
        if (SelectedSection == section)
        {
            return;
        }

        SelectedSection = section;
        CurrentSection = _sections[section];

        foreach (NavItemViewModel item in PrimaryNavItems)
        {
            item.IsSelected = item.Section == section;
        }

        SettingsNavItem.IsSelected = SettingsNavItem.Section == section;
    }

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

    [RelayCommand]
    private void ToggleTheme() => _themeService.ToggleLightDark();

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

        CancellationTokenSource? cts = Interlocked.Exchange(ref _refreshCts, null);
        cts?.Cancel();
        cts?.Dispose();

        LibrarySection.Dispose();
        ContinueReadingSection.Dispose();
        FavoritesSection.Dispose();
        SettingsSection.Dispose();
        GlassTuner.Dispose();
    }

    private void OnThemeChanged(object? sender, EventArgs e) => SyncThemeProperties();

    private void OnLibraryDataChanged(object? sender, EventArgs e) => _ = RefreshLibrarySnapshotAsync();

    private void SyncThemeProperties()
    {
        IsDarkTheme = _themeService.IsDarkTheme;
        IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;
        GlassTuningOptions.Shared.ApplyThemeDefaultsIfUnmodified(IsDarkTheme);
    }
}
