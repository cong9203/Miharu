using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Infrastructure.Persistence;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Root ViewModel for the Desktop Shell (<see cref="MainWindow"/>), managing sidebar navigation,
/// collapsible floating glass rail state, theme polarity, and startup initialization status.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    public const double ExpandedSidebarWidth = 228.0;
    public const double CollapsedSidebarWidth = 64.0;

    private readonly ThemeService _themeService;
    private readonly IReadOnlyDictionary<NavSection, SectionViewModelBase> _sections;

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

    public MainWindowViewModel(ThemeService themeService, DefaultDatabasePathProvider databasePathProvider)
    {
        _themeService = themeService;

        LibraryNavItem = new NavItemViewModel(NavSection.Library, "Library", MiharuIconKind.Books, new RelayCommand(() => SelectSection(NavSection.Library))) { IsSelected = true };
        ContinueReadingNavItem = new NavItemViewModel(NavSection.ContinueReading, "Continue Reading", MiharuIconKind.ClockCounterClockwise, new RelayCommand(() => SelectSection(NavSection.ContinueReading)));
        FavoritesNavItem = new NavItemViewModel(NavSection.Favorites, "Favorites", MiharuIconKind.Heart, new RelayCommand(() => SelectSection(NavSection.Favorites)));
        SettingsNavItem = new NavItemViewModel(NavSection.Settings, "Settings", MiharuIconKind.Gear, new RelayCommand(() => SelectSection(NavSection.Settings)));

        PrimaryNavItems = [LibraryNavItem, ContinueReadingNavItem, FavoritesNavItem];

        SettingsSection = new SettingsSectionViewModel(themeService, databasePathProvider);
        _sections = new Dictionary<NavSection, SectionViewModelBase>
        {
            [NavSection.Library] = new SectionPlaceholderViewModel(
                NavSection.Library,
                "Library",
                "Your local manga shelves, cleanly organized.",
                "Add local manga folders to scan CBZ/ZIP archives and loose-image chapters with automatic WebP covers and adaptive dominant color.",
                "Full Library Grid, Manga Cards & Folder Scanner arrive in Brief #6.",
                MiharuIconKind.Books),
            [NavSection.ContinueReading] = new SectionPlaceholderViewModel(
                NavSection.ContinueReading,
                "Continue Reading",
                "Pick up right where you left off.",
                "Recently opened chapters and reading progress across all series will appear here automatically.",
                "Continue Reading shelf wiring arrives in Brief #6.",
                MiharuIconKind.ClockCounterClockwise),
            [NavSection.Favorites] = new SectionPlaceholderViewModel(
                NavSection.Favorites,
                "Favorites",
                "Quick access to your bookmarked series.",
                "Starred manga series are preserved across library rescans and displayed here.",
                "Favorites filtering and cover grid arrive in Brief #6.",
                MiharuIconKind.Heart),
            [NavSection.Settings] = SettingsSection
        };

        _currentSection = _sections[NavSection.Library];

        SyncThemeProperties();
        _themeService.ThemeChanged += (_, _) => SyncThemeProperties();
    }

    public NavItemViewModel LibraryNavItem { get; }
    public NavItemViewModel ContinueReadingNavItem { get; }
    public NavItemViewModel FavoritesNavItem { get; }
    public NavItemViewModel SettingsNavItem { get; }

    public IReadOnlyList<NavItemViewModel> PrimaryNavItems { get; }

    public SettingsSectionViewModel SettingsSection { get; }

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

    public void NotifyDatabaseReady() =>
        SettingsSection.UpdateDatabaseStatus("Ready (SQLite WAL mode active)");

    public void NotifyDatabaseError(string message) =>
        SettingsSection.UpdateDatabaseStatus($"Initialization error: {message}");

    private void SyncThemeProperties()
    {
        IsDarkTheme = _themeService.IsDarkTheme;
        IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;
    }
}
