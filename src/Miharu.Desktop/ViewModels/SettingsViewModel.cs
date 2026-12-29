using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Reader;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.Persistence;
using Miharu.ReadingEngine.Layout;
using Miharu.ReadingEngine.Session;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Categories displayed in the integrated Settings tab.
/// </summary>
public enum SettingsCategory
{
    General,
    LibraryAndReader,
    Pixiv,
    StorageAndBackup,
    KeyboardShortcuts,
    About
}

/// <summary>
/// Category navigation item for <see cref="SettingsViewModel"/>.
/// </summary>
public sealed partial class SettingsCategoryItemViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public SettingsCategoryItemViewModel(
        SettingsCategory category,
        string title,
        MiharuIconKind icon,
        IRelayCommand selectCommand)
    {
        Category = category;
        Title = title;
        Icon = icon;
        SelectCommand = selectCommand;
    }

    public SettingsCategory Category { get; }
    public string Title { get; }
    public MiharuIconKind Icon { get; }
    public IRelayCommand SelectCommand { get; }
}

/// <summary>
/// Selectable global accent swatch displayed in General Settings, adapting live between Light and Dark hex variants.
/// </summary>
public sealed partial class AccentSwatchViewModel : ObservableObject
{
    private readonly AccentPreset _preset;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private IBrush _swatchBrush;

    public AccentSwatchViewModel(AccentPreset preset, bool isDarkTheme, bool isSelected, IRelayCommand selectCommand)
    {
        _preset = preset;
        Name = preset.Name;
        Hex = preset.LightHex;
        _swatchBrush = new SolidColorBrush(Color.Parse(preset.GetHex(isDarkTheme)));
        SelectCommand = selectCommand;
        _isSelected = isSelected;
    }

    public string Name { get; }
    public string Hex { get; }
    public IRelayCommand SelectCommand { get; }

    public void UpdateThemeVariant(bool isDarkTheme)
    {
        SwatchBrush = new SolidColorBrush(Color.Parse(_preset.GetHex(isDarkTheme)));
    }
}

/// <summary>
/// Typed option item for Settings <c>ComboBox</c> dropdowns.
/// </summary>
public sealed record SettingsOptionItem<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Read-only shortcut entry displayed in the Keyboard Shortcuts category.
/// </summary>
public sealed record KeyboardShortcutEntry(string Keys, string Action);

/// <summary>
/// Open-source library attribution displayed in the About Third-Party Licenses dialog.
/// </summary>
public sealed record ThirdPartyLicenseEntry(string Name, string License, string Description);

/// <summary>
/// ViewModel for the integrated Settings tab hosted inside <see cref="MainWindow"/>,
/// with instant-apply persistence across all 5 categories and confirmation dialogs.
/// </summary>
public sealed partial class SettingsViewModel : SectionViewModelBase, IDisposable
{
    private readonly AppSettingsService _settingsService;
    private readonly ThemeService _themeService;
    private readonly DefaultDatabasePathProvider _databasePathProvider;
    private readonly DefaultCachePathProvider _cachePathProvider;
    private readonly LibraryOrchestrator _orchestrator;
    private readonly AsyncCoverImageLoader _coverLoader;
    private readonly IFolderPickerService _folderPicker;
    private readonly AppUpdateService _updateService;
    private readonly IPixivAuthService _pixivAuthService;
    private readonly PixivDataSyncBus _pixivSyncBus;

    private CancellationTokenSource? _pixivCheckCts;
    private bool _isSyncing;
    private bool _disposed;
    private Func<Task>? _pendingConfirmationAction;

    [ObservableProperty]
    private SettingsCategory _selectedCategory = SettingsCategory.General;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    [ObservableProperty]
    private bool _isModalOpen;

    // General / Appearance
    [ObservableProperty]
    private ThemePreference _selectedThemePreference = ThemePreference.System;

    [ObservableProperty]
    private bool _isAdaptiveCoverTintEnabled = true;

    [ObservableProperty]
    private bool _isAmbientTintEnabled = true;

    // General / App Behavior
    [ObservableProperty]
    private bool _startMaximized;

    [ObservableProperty]
    private bool _startDirectlyInLastReading;

    [ObservableProperty]
    private bool _startInLastReadingLibraryOnly;

    // Library
    [ObservableProperty]
    private bool _autoScanOnStartup = true;

    [ObservableProperty]
    private LibrarySortOptionItem _selectedDefaultSort;

    [ObservableProperty]
    private bool _hasLibraryRoots;

    [ObservableProperty]
    private bool _isScanning;

    // Reader Preferences
    [ObservableProperty]
    private SettingsOptionItem<ReadingMode> _selectedDefaultReadingMode;

    [ObservableProperty]
    private SettingsOptionItem<ReadingDirection> _selectedDefaultReadingDirection;

    [ObservableProperty]
    private bool _defaultOffsetFirstPage = true;

    [ObservableProperty]
    private SettingsOptionItem<FitMode> _selectedDefaultFitMode;

    [ObservableProperty]
    private SettingsOptionItem<ReaderBackgroundTone> _selectedDefaultReaderBackground;

    [ObservableProperty]
    private SettingsOptionItem<ChapterTransitionMode> _selectedDefaultChapterTransition;

    [ObservableProperty]
    private bool _isHudAutoHideEnabled = true;

    [ObservableProperty]
    private bool _defaultAutoCropWhiteMargins;

    [ObservableProperty]
    private bool _startReadingInFullscreen;

    // Storage & Backup
    [ObservableProperty]
    private double _ramCacheLimitIndex = 1.0;

    [ObservableProperty]
    private string _coverCacheSizeLabel = "Calculating...";

    [ObservableProperty]
    private bool _isStorageBusy;

    [ObservableProperty]
    private string _storageStatusText = string.Empty;

    [ObservableProperty]
    private string _databaseStatus = "Initializing SQLite database...";

    // About & Updates
    [ObservableProperty]
    private bool _autoCheckUpdatesOnStartup = true;

    [ObservableProperty]
    private bool _isCheckingUpdates;

    [ObservableProperty]
    private bool _isInstallingUpdate;

    [ObservableProperty]
    private bool _hasPendingUpdate;

    [ObservableProperty]
    private string _updateStatusText = string.Empty;

    // Pixiv — Online (future Downloads settings will sit cleanly alongside this group)
    [ObservableProperty]
    private string _pixivRefreshToken = string.Empty;

    [ObservableProperty]
    private bool _isPixivTokenRevealed;

    [ObservableProperty]
    private bool _isCheckingPixivToken;

    [ObservableProperty]
    private string _pixivAuthStatusText = string.Empty;

    [ObservableProperty]
    private bool _isPixivAuthSuccess;

    [ObservableProperty]
    private bool _isPixivAuthError;

    [ObservableProperty]
    private PixivReadingQuality _pixivReadingQuality = PixivReadingQuality.Good;

    [ObservableProperty]
    private double _pixivPreloadNextPages = 2.0;

    // In-view Confirmation & Third-Party Licenses Overlays
    [ObservableProperty]
    private bool _isConfirmationOpen;

    [ObservableProperty]
    private bool _isConfirmationDestructive;

    [ObservableProperty]
    private string _confirmationTitle = string.Empty;

    [ObservableProperty]
    private string _confirmationMessage = string.Empty;

    [ObservableProperty]
    private string _confirmationConfirmLabel = "Confirm";

    [ObservableProperty]
    private bool _isLicensesDialogOpen;

    public SettingsViewModel(
        AppSettingsService settingsService,
        ThemeService themeService,
        DefaultDatabasePathProvider databasePathProvider,
        DefaultCachePathProvider cachePathProvider,
        LibraryOrchestrator orchestrator,
        AsyncCoverImageLoader coverLoader,
        IFolderPickerService folderPicker,
        AppUpdateService updateService,
        IPixivAuthService pixivAuthService,
        PixivDataSyncBus pixivSyncBus)
        : base(
            NavSection.Settings,
            "Settings",
            "Customize appearance, library, reader, Pixiv, and storage.")
    {
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(databasePathProvider);
        ArgumentNullException.ThrowIfNull(cachePathProvider);
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(coverLoader);
        ArgumentNullException.ThrowIfNull(folderPicker);
        ArgumentNullException.ThrowIfNull(updateService);
        ArgumentNullException.ThrowIfNull(pixivAuthService);
        ArgumentNullException.ThrowIfNull(pixivSyncBus);

        _settingsService = settingsService;
        _themeService = themeService;
        _databasePathProvider = databasePathProvider;
        _cachePathProvider = cachePathProvider;
        _orchestrator = orchestrator;
        _coverLoader = coverLoader;
        _folderPicker = folderPicker;
        _updateService = updateService;
        _pixivAuthService = pixivAuthService;
        _pixivSyncBus = pixivSyncBus;

        AppVersionLabel = updateService.CurrentVersionLabel;
        StorageModeLabel = databasePathProvider.Mode.ToString();
        _updateStatusText = updateService.IsInstalled
            ? "Check GitHub Releases for newer versions."
            : "Unpacked/development build (auto-updates activate in installed releases).";

        Categories =
        [
            new SettingsCategoryItemViewModel(SettingsCategory.General, "General", MiharuIconKind.SlidersHorizontal, new RelayCommand(() => SelectCategory(SettingsCategory.General))) { IsSelected = true },
            new SettingsCategoryItemViewModel(SettingsCategory.LibraryAndReader, "Library & Reader", MiharuIconKind.BookOpenText, new RelayCommand(() => SelectCategory(SettingsCategory.LibraryAndReader))),
            new SettingsCategoryItemViewModel(SettingsCategory.Pixiv, "Pixiv", MiharuIconKind.Palette, new RelayCommand(() => SelectCategory(SettingsCategory.Pixiv))),
            new SettingsCategoryItemViewModel(SettingsCategory.StorageAndBackup, "Storage & Backup", MiharuIconKind.Folder, new RelayCommand(() => SelectCategory(SettingsCategory.StorageAndBackup))),
            new SettingsCategoryItemViewModel(SettingsCategory.KeyboardShortcuts, "Keyboard Shortcuts", MiharuIconKind.List, new RelayCommand(() => SelectCategory(SettingsCategory.KeyboardShortcuts))),
            new SettingsCategoryItemViewModel(SettingsCategory.About, "About", MiharuIconKind.Info, new RelayCommand(() => SelectCategory(SettingsCategory.About)))
        ];

        bool isDark = _themeService.IsDarkTheme;
        AccentSwatches = ThemeService.AccentPresets
            .Select(preset => new AccentSwatchViewModel(
                preset,
                isDark,
                string.Equals(preset.LightHex, _themeService.GlobalAccentHex, StringComparison.OrdinalIgnoreCase),
                new RelayCommand(() => SelectAccent(preset.LightHex))))
            .ToArray();

        DefaultAccentSwatch = AccentSwatches[0];
        OtherAccentSwatches = AccentSwatches.Skip(1).ToArray();

        DefaultSortOptions =
        [
            new LibrarySortOptionItem(LibrarySortOption.TitleAscending, "Title (A–Z)"),
            new LibrarySortOptionItem(LibrarySortOption.RecentlyAdded, "Recently Added"),
            new LibrarySortOptionItem(LibrarySortOption.RecentlyRead, "Recently Read")
        ];

        ReadingModeOptions =
        [
            new SettingsOptionItem<ReadingMode>(ReadingMode.SinglePage, "Single"),
            new SettingsOptionItem<ReadingMode>(ReadingMode.DoublePage, "Double"),
            new SettingsOptionItem<ReadingMode>(ReadingMode.Webtoon, "Webtoon")
        ];

        ReadingDirectionOptions =
        [
            new SettingsOptionItem<ReadingDirection>(ReadingDirection.RightToLeft, "Right to Left"),
            new SettingsOptionItem<ReadingDirection>(ReadingDirection.LeftToRight, "Left to Right")
        ];

        FitModeOptions =
        [
            new SettingsOptionItem<FitMode>(FitMode.FitHeight, "Fit Height"),
            new SettingsOptionItem<FitMode>(FitMode.FitWidth, "Fit Width"),
            new SettingsOptionItem<FitMode>(FitMode.FitPage, "Fit Best")
        ];

        ReaderBackgroundOptions =
        [
            new SettingsOptionItem<ReaderBackgroundTone>(ReaderBackgroundTone.Theme, "Theme"),
            new SettingsOptionItem<ReaderBackgroundTone>(ReaderBackgroundTone.Dark, "Dark"),
            new SettingsOptionItem<ReaderBackgroundTone>(ReaderBackgroundTone.PureBlack, "Pure Black")
        ];

        ChapterTransitionOptions =
        [
            new SettingsOptionItem<ChapterTransitionMode>(ChapterTransitionMode.Interstitial, "Interstitial"),
            new SettingsOptionItem<ChapterTransitionMode>(ChapterTransitionMode.Seamless, "Direct")
        ];

        NavigationShortcuts =
        [
            new("← / →", "Previous / Next page (respects reading direction)"),
            new("A / D", "Previous / Next page (respects reading direction)"),
            new("↑ / ↓ or W / S", "Scroll vertically (Webtoon) or Previous / Next page"),
            new("Space / PgDn", "Next page or scroll down"),
            new("PgUp", "Previous page or scroll up"),
            new("Home / End", "Jump to first / last page")
        ];

        ReaderShortcuts =
        [
            new("Ctrl + Wheel", "Zoom in or out anchored at cursor"),
            new("Double-click", "Toggle zoom / reset zoom"),
            new("+ / - / 0", "Zoom in, zoom out, reset zoom"),
            new("F / F11", "Toggle fullscreen"),
            new("H", "Show or hide floating HUD"),
            new("Esc", "Close popover, exit fullscreen, or close reader")
        ];

        ThirdPartyLicenses =
        [
            new("Avalonia UI", "MIT", "Cross-platform .NET UI framework powering Miharu's Zero-Theme desktop interface."),
            new("SkiaSharp", "MIT", "2D graphics engine used for zero-copy manga page rendering and cover processing."),
            new("Microsoft.Data.Sqlite", "MIT", "Embedded SQLite persistence for local library and Pixiv storage."),
            new("CommunityToolkit.Mvvm", "MIT", "Source-generated MVVM observables and relay commands."),
            new("Velopack", "MIT", "Desktop packaging and GitHub Releases auto-update framework."),
            new("SharpCompress", "MIT", "Pure C# decompression engine for CBR (RAR/RAR5) and CB7 (7-Zip) comic archives."),
            new("PDFium", "Apache-2.0", "Open-source PDF rendering engine (via bblanchon/pdfium-binaries) for high-DPI PDF pages."),
            new("Phosphor Icons", "MIT", "Official Bold and Fill SVG icon geometry rendered via MiharuIcon.")
        ];

        _selectedThemePreference = _themeService.Preference;
        _selectedDefaultSort = DefaultSortOptions[0];
        _selectedDefaultReadingMode = ReadingModeOptions[0];
        _selectedDefaultReadingDirection = ReadingDirectionOptions[0];
        _selectedDefaultFitMode = FitModeOptions[0];
        _selectedDefaultReaderBackground = ReaderBackgroundOptions[1];
        _selectedDefaultChapterTransition = ChapterTransitionOptions[0];
        _ramCacheLimitIndex = 1.0;

        SyncFromServices();
        _themeService.ThemeChanged += OnThemeChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;
        _orchestrator.ScanStateChanged += OnScanStateChanged;
    }

    public event EventHandler? CloseRequested;

    public IReadOnlyList<SettingsCategoryItemViewModel> Categories { get; }
    public IReadOnlyList<AccentSwatchViewModel> AccentSwatches { get; }
    public AccentSwatchViewModel DefaultAccentSwatch { get; }
    public IReadOnlyList<AccentSwatchViewModel> OtherAccentSwatches { get; }

    public bool IsAutoThemeSelected => SelectedThemePreference == ThemePreference.System;
    public bool IsLightThemeSelected => SelectedThemePreference == ThemePreference.Light;
    public bool IsDarkThemeSelected => SelectedThemePreference == ThemePreference.Dark;
    public IReadOnlyList<LibrarySortOptionItem> DefaultSortOptions { get; }
    public IReadOnlyList<SettingsOptionItem<ReadingMode>> ReadingModeOptions { get; }
    public IReadOnlyList<SettingsOptionItem<ReadingDirection>> ReadingDirectionOptions { get; }
    public IReadOnlyList<SettingsOptionItem<FitMode>> FitModeOptions { get; }
    public IReadOnlyList<SettingsOptionItem<ReaderBackgroundTone>> ReaderBackgroundOptions { get; }
    public IReadOnlyList<SettingsOptionItem<ChapterTransitionMode>> ChapterTransitionOptions { get; }
    public IReadOnlyList<KeyboardShortcutEntry> NavigationShortcuts { get; }
    public IReadOnlyList<KeyboardShortcutEntry> ReaderShortcuts { get; }
    public IReadOnlyList<ThirdPartyLicenseEntry> ThirdPartyLicenses { get; }

    public string RamCacheLimitLabel
    {
        get
        {
            int idx = Math.Clamp((int)Math.Round(RamCacheLimitIndex), 0, AppSettings.SupportedRamCacheLimitsMb.Length - 1);
            return $"{AppSettings.SupportedRamCacheLimitsMb[idx]} MB";
        }
    }

    public ObservableCollection<LibraryRootItemViewModel> LibraryRoots { get; } = [];

    public string AppVersionLabel { get; }
    public string StorageModeLabel { get; }

    public bool IsGeneralSelected => SelectedCategory == SettingsCategory.General;
    public bool IsLibraryAndReaderSelected => SelectedCategory == SettingsCategory.LibraryAndReader;
    public bool IsPixivSelected => SelectedCategory == SettingsCategory.Pixiv;
    public bool IsStorageAndBackupSelected => SelectedCategory == SettingsCategory.StorageAndBackup;
    public bool IsKeyboardShortcutsSelected => SelectedCategory == SettingsCategory.KeyboardShortcuts;
    public bool IsAboutSelected => SelectedCategory == SettingsCategory.About;

    public string SelectedCategoryTitle => SelectedCategory switch
    {
        SettingsCategory.LibraryAndReader => "Library & Reader",
        SettingsCategory.Pixiv => "Pixiv",
        SettingsCategory.StorageAndBackup => "Storage & Backup",
        SettingsCategory.KeyboardShortcuts => "Keyboard Shortcuts",
        SettingsCategory.About => "About",
        _ => "General"
    };

    public bool HasPixivAuthStatus => !string.IsNullOrWhiteSpace(PixivAuthStatusText);
    public bool IsPixivAuthNeutral => HasPixivAuthStatus && !IsPixivAuthSuccess && !IsPixivAuthError;
    public char PixivTokenPasswordChar => IsPixivTokenRevealed ? '\0' : '•';
    public MiharuIconKind PixivTokenRevealIcon => IsPixivTokenRevealed ? MiharuIconKind.EyeSlash : MiharuIconKind.Eye;
    public string PixivTokenRevealTooltip => IsPixivTokenRevealed ? "Hide token" : "Show token";
    public bool IsPixivFastQuality => PixivReadingQuality == PixivReadingQuality.Fast;
    public bool IsPixivGoodQuality => PixivReadingQuality == PixivReadingQuality.Good;
    public bool IsPixivOriginalQuality => PixivReadingQuality == PixivReadingQuality.Original;
    public string PixivPreloadValueLabel
    {
        get
        {
            int count = PixivPreloadWindowCalculator.ClampPreloadCount((int)Math.Round(PixivPreloadNextPages));
            return count switch
            {
                0 => "Off",
                1 => "1 page",
                _ => $"{count} pages"
            };
        }
    }

    public bool HasNoLibraryRoots => !HasLibraryRoots;
    public bool HasStorageStatus => !string.IsNullOrWhiteSpace(StorageStatusText);
    public bool CanInstallUpdate => HasPendingUpdate && !IsInstallingUpdate;

    partial void OnSelectedCategoryChanged(SettingsCategory value)
    {
        foreach (SettingsCategoryItemViewModel item in Categories)
        {
            item.IsSelected = item.Category == value;
        }

        OnPropertyChanged(nameof(IsGeneralSelected));
        OnPropertyChanged(nameof(IsLibraryAndReaderSelected));
        OnPropertyChanged(nameof(IsPixivSelected));
        OnPropertyChanged(nameof(IsStorageAndBackupSelected));
        OnPropertyChanged(nameof(IsKeyboardShortcutsSelected));
        OnPropertyChanged(nameof(IsAboutSelected));
        OnPropertyChanged(nameof(SelectedCategoryTitle));

        if (value == SettingsCategory.StorageAndBackup)
        {
            _ = RefreshCoverCacheSizeAsync();
        }
    }

    partial void OnHasLibraryRootsChanged(bool value)
    {
        OnPropertyChanged(nameof(HasNoLibraryRoots));
        RefreshLibraryCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsScanningChanged(bool value) => RefreshLibraryCommand.NotifyCanExecuteChanged();

    partial void OnIsStorageBusyChanged(bool value)
    {
        ClearCoverCacheCommand.NotifyCanExecuteChanged();
        ExportBackupCommand.NotifyCanExecuteChanged();
        RestoreBackupCommand.NotifyCanExecuteChanged();
    }

    partial void OnStorageStatusTextChanged(string value) => OnPropertyChanged(nameof(HasStorageStatus));

    partial void OnIsCheckingUpdatesChanged(bool value) => CheckForUpdatesCommand.NotifyCanExecuteChanged();

    partial void OnIsInstallingUpdateChanged(bool value)
    {
        OnPropertyChanged(nameof(CanInstallUpdate));
        CheckForUpdatesCommand.NotifyCanExecuteChanged();
        InstallUpdateCommand.NotifyCanExecuteChanged();
    }

    partial void OnHasPendingUpdateChanged(bool value)
    {
        OnPropertyChanged(nameof(CanInstallUpdate));
        InstallUpdateCommand.NotifyCanExecuteChanged();
    }

    // Instant-apply property change handlers
    partial void OnSelectedThemePreferenceChanged(ThemePreference value)
    {
        OnPropertyChanged(nameof(IsAutoThemeSelected));
        OnPropertyChanged(nameof(IsLightThemeSelected));
        OnPropertyChanged(nameof(IsDarkThemeSelected));

        if (_isSyncing)
        {
            return;
        }

        _themeService.SetThemePreference(value);
        _settingsService.Update(s => s with { ThemeMode = value });
    }

    [RelayCommand]
    private void SelectAutoTheme() => SelectedThemePreference = ThemePreference.System;

    [RelayCommand]
    private void SelectLightTheme() => SelectedThemePreference = ThemePreference.Light;

    [RelayCommand]
    private void SelectDarkTheme() => SelectedThemePreference = ThemePreference.Dark;

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);

    partial void OnIsAdaptiveCoverTintEnabledChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _themeService.SetAdaptiveCoverTintEnabled(value);
        _settingsService.Update(s => s with { IsAdaptiveCoverTintEnabled = value });
    }

    partial void OnIsGlassTransparencyEnabledChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _themeService.SetGlassTransparencyEnabled(value);
        _settingsService.Update(s => s with { IsGlassTransparencyEnabled = value });
    }

    partial void OnIsAmbientTintEnabledChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _themeService.SetAmbientTintEnabled(value);
        _settingsService.Update(s => s with { IsAmbientTintEnabled = value });
    }

    partial void OnStartMaximizedChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { StartMaximized = value });
    }

    partial void OnStartDirectlyInLastReadingChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { StartDirectlyInLastReading = value });
    }

    partial void OnStartInLastReadingLibraryOnlyChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { StartInLastReadingLibraryOnly = value });
    }

    partial void OnAutoScanOnStartupChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { AutoScanOnStartup = value });
    }

    partial void OnSelectedDefaultSortChanged(LibrarySortOptionItem value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultSort = value.Value });
    }

    partial void OnSelectedDefaultReadingModeChanged(SettingsOptionItem<ReadingMode> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultReadingMode = value.Value });
    }

    partial void OnSelectedDefaultReadingDirectionChanged(SettingsOptionItem<ReadingDirection> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultReadingDirection = value.Value });
    }

    partial void OnDefaultOffsetFirstPageChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultOffsetFirstPage = value });
    }

    partial void OnSelectedDefaultFitModeChanged(SettingsOptionItem<FitMode> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultFitMode = value.Value });
    }

    partial void OnSelectedDefaultReaderBackgroundChanged(SettingsOptionItem<ReaderBackgroundTone> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultReaderBackground = value.Value });
    }

    partial void OnSelectedDefaultChapterTransitionChanged(SettingsOptionItem<ChapterTransitionMode> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultChapterTransition = value.Value });
    }

    partial void OnIsHudAutoHideEnabledChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { IsHudAutoHideEnabled = value });
    }

    partial void OnDefaultAutoCropWhiteMarginsChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultAutoCropWhiteMargins = value });
    }

    partial void OnStartReadingInFullscreenChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { StartReadingInFullscreen = value });
    }

    partial void OnRamCacheLimitIndexChanged(double value)
    {
        OnPropertyChanged(nameof(RamCacheLimitLabel));

        if (_isSyncing)
        {
            return;
        }

        int idx = Math.Clamp((int)Math.Round(value), 0, AppSettings.SupportedRamCacheLimitsMb.Length - 1);
        int mb = AppSettings.SupportedRamCacheLimitsMb[idx];
        _settingsService.Update(s => s with { ReaderRamCacheLimitMb = mb });
    }

    partial void OnAutoCheckUpdatesOnStartupChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { AutoCheckUpdatesOnStartup = value });
    }

    partial void OnPixivRefreshTokenChanged(string value)
    {
        if (_isSyncing)
        {
            return;
        }

        string normalized = value?.Trim() ?? string.Empty;
        _pixivAuthService.ConfigureRefreshToken(normalized);
        _settingsService.Update(s => s with { PixivRefreshToken = normalized });
        _pixivSyncBus.NotifyAuthStateChanged();

        if (string.IsNullOrWhiteSpace(normalized))
        {
            IsPixivAuthSuccess = false;
            IsPixivAuthError = false;
            PixivAuthStatusText = string.Empty;
        }
    }

    partial void OnIsPixivTokenRevealedChanged(bool value)
    {
        OnPropertyChanged(nameof(PixivTokenPasswordChar));
        OnPropertyChanged(nameof(PixivTokenRevealIcon));
        OnPropertyChanged(nameof(PixivTokenRevealTooltip));
    }

    partial void OnIsCheckingPixivTokenChanged(bool value) => CheckPixivTokenCommand.NotifyCanExecuteChanged();

    partial void OnPixivAuthStatusTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasPixivAuthStatus));
        OnPropertyChanged(nameof(IsPixivAuthNeutral));
    }

    partial void OnIsPixivAuthSuccessChanged(bool value) => OnPropertyChanged(nameof(IsPixivAuthNeutral));

    partial void OnIsPixivAuthErrorChanged(bool value) => OnPropertyChanged(nameof(IsPixivAuthNeutral));

    partial void OnPixivReadingQualityChanged(PixivReadingQuality value)
    {
        OnPropertyChanged(nameof(IsPixivFastQuality));
        OnPropertyChanged(nameof(IsPixivGoodQuality));
        OnPropertyChanged(nameof(IsPixivOriginalQuality));

        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { PixivReadingQuality = value });
    }

    partial void OnPixivPreloadNextPagesChanged(double value)
    {
        int clamped = PixivPreloadWindowCalculator.ClampPreloadCount((int)Math.Round(value));
        if (Math.Abs(value - clamped) > 0.001)
        {
            PixivPreloadNextPages = clamped;
            return;
        }

        OnPropertyChanged(nameof(PixivPreloadValueLabel));

        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { PixivPreloadNextPages = clamped });
    }

    [RelayCommand]
    private void TogglePixivTokenReveal() => IsPixivTokenRevealed = !IsPixivTokenRevealed;

    [RelayCommand]
    private void SelectPixivFastQuality() => PixivReadingQuality = PixivReadingQuality.Fast;

    [RelayCommand]
    private void SelectPixivGoodQuality() => PixivReadingQuality = PixivReadingQuality.Good;

    [RelayCommand]
    private void SelectPixivOriginalQuality() => PixivReadingQuality = PixivReadingQuality.Original;

    [RelayCommand(CanExecute = nameof(CanCheckPixivToken))]
    private async Task CheckPixivTokenAsync()
    {
        CancellationTokenSource? previous = Interlocked.Exchange(ref _pixivCheckCts, new CancellationTokenSource());
        previous?.Cancel();
        previous?.Dispose();

        CancellationToken ct = _pixivCheckCts?.Token ?? CancellationToken.None;
        string token = PixivRefreshToken?.Trim() ?? string.Empty;

        IsCheckingPixivToken = true;
        IsPixivAuthSuccess = false;
        IsPixivAuthError = false;
        PixivAuthStatusText = "Checking...";

        try
        {
            PixivAuthValidationResult result = await _pixivAuthService
                .ValidateRefreshTokenAsync(token, ct)
                .ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            if (result.IsValid)
            {
                string finalToken = result.UpdatedRefreshToken ?? token;
                if (!string.Equals(finalToken, _settingsService.Current.PixivRefreshToken, StringComparison.Ordinal))
                {
                    _settingsService.Update(s => s with { PixivRefreshToken = finalToken });
                }

                IsPixivAuthSuccess = true;
                IsPixivAuthError = false;
                PixivAuthStatusText = $"Logged in as {result.UserName ?? "Pixiv User"}";
                _pixivSyncBus.NotifyAuthStateChanged();
            }
            else
            {
                IsPixivAuthSuccess = false;
                IsPixivAuthError = true;
                PixivAuthStatusText = result.ErrorMessage ?? "Invalid or expired refresh token.";
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer validation or close.
        }
        catch (Exception)
        {
            if (!_disposed)
            {
                IsPixivAuthSuccess = false;
                IsPixivAuthError = true;
                PixivAuthStatusText = "Could not verify Pixiv token.";
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsCheckingPixivToken = false;
            }
        }
    }

    private bool CanCheckPixivToken() => !IsCheckingPixivToken;

    public void OpenCategory(SettingsCategory category)
    {
        SelectedCategory = category;
        OnActivated();
    }

    public void OnActivated()
    {
        if (SelectedCategory == SettingsCategory.StorageAndBackup)
        {
            _ = RefreshCoverCacheSizeAsync();
        }
    }

    public void ApplySnapshot(LibrarySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        LibraryRoots.Clear();
        foreach (LibraryRoot root in snapshot.Roots)
        {
            Guid rootId = root.Id;
            LibraryRoots.Add(new LibraryRootItemViewModel(
                root,
                new AsyncRelayCommand(() => RemoveFolderAsync(rootId))));
        }

        HasLibraryRoots = LibraryRoots.Count > 0;
    }

    public void UpdateDatabaseStatus(string status) => DatabaseStatus = status;

    public void ApplyStartupUpdateCheckResult(UpdateCheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        HasPendingUpdate = result.IsUpdateAvailable;
        UpdateStatusText = result.StatusMessage;
    }

    [RelayCommand]
    private void SelectCategory(SettingsCategory category) => SelectedCategory = category;

    [RelayCommand]
    private void SelectAccent(string hex)
    {
        _themeService.SetGlobalAccent(hex);
        _settingsService.Update(s => s with { AccentHex = _themeService.GlobalAccentHex });
    }

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        string? folderPath = await _folderPicker.PickFolderAsync("Select Manga Library Folder").ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return;
        }

        await _orchestrator.AddRootAndScanAsync(folderPath).ConfigureAwait(true);
    }

    [RelayCommand]
    private Task RemoveFolderAsync(Guid rootId) => _orchestrator.RemoveRootAsync(rootId);

    [RelayCommand(CanExecute = nameof(CanRefreshLibrary))]
    private Task RefreshLibraryAsync() => _orchestrator.RescanAllAsync();

    private bool CanRefreshLibrary() => HasLibraryRoots && !IsScanning;

    [RelayCommand(CanExecute = nameof(CanRunStorageAction))]
    private async Task ClearCoverCacheAsync()
    {
        IsStorageBusy = true;
        StorageStatusText = "Clearing cover cache...";
        try
        {
            await _orchestrator
                .ClearCoverCacheAsync(_cachePathProvider.CoverCacheDirectory, _coverLoader)
                .ConfigureAwait(true);
            StorageStatusText = "Cover cache cleared. Covers regenerate automatically on next scan.";
            await RefreshCoverCacheSizeAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.ClearCoverCacheAsync", ex);
            StorageStatusText = $"Failed to clear cover cache: {ex.Message}";
        }
        finally
        {
            IsStorageBusy = false;
        }
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        OpenDirectoryInExplorer(_settingsService.DataDirectoryPath);
    }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        OpenDirectoryInExplorer(CrashLogger.LogsDirectoryPath);
    }

    [RelayCommand(CanExecute = nameof(CanRunStorageAction))]
    private async Task ExportBackupAsync()
    {
        string suggestedName = $"miharu-backup-{DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.db";
        string? destination = await _folderPicker.PickSaveFileAsync(
            title: "Export Database Backup",
            suggestedFileName: suggestedName,
            defaultExtension: "db",
            filterName: "SQLite Database",
            patterns: ["*.db"]).ConfigureAwait(true);

        if (string.IsNullOrWhiteSpace(destination))
        {
            return;
        }

        IsStorageBusy = true;
        StorageStatusText = "Exporting database backup...";
        try
        {
            await _orchestrator.ExportDatabaseBackupAsync(destination).ConfigureAwait(true);
            StorageStatusText = $"Backup exported to {Path.GetFileName(destination)}.";
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.ExportBackupAsync", ex, $"Destination={destination}");
            StorageStatusText = $"Backup export failed: {ex.Message}";
        }
        finally
        {
            IsStorageBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunStorageAction))]
    private async Task RestoreBackupAsync()
    {
        string? sourcePath = await _folderPicker.PickOpenFileAsync(
            title: "Select Database Backup to Restore",
            filterName: "SQLite Database",
            patterns: ["*.db"]).ConfigureAwait(true);

        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return;
        }

        OpenConfirmation(
            title: "Restore Database Backup",
            message: $"Replace your current library database with \"{Path.GetFileName(sourcePath)}\"? Existing library entries and reading progress will be overwritten.",
            confirmLabel: "Restore Backup",
            onConfirm: () => ExecuteRestoreBackupAsync(sourcePath));
    }

    private bool CanRunStorageAction() => !IsStorageBusy;

    [RelayCommand(CanExecute = nameof(CanCheckForUpdates))]
    private async Task CheckForUpdatesAsync()
    {
        IsCheckingUpdates = true;
        UpdateStatusText = "Checking for updates...";
        try
        {
            UpdateCheckResult result = await _updateService.CheckForUpdatesAsync().ConfigureAwait(true);
            HasPendingUpdate = result.IsUpdateAvailable;
            UpdateStatusText = result.StatusMessage;
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    private bool CanCheckForUpdates() => !IsCheckingUpdates && !IsInstallingUpdate;

    [RelayCommand(CanExecute = nameof(CanInstallUpdate))]
    private async Task InstallUpdateAsync()
    {
        IsInstallingUpdate = true;
        UpdateStatusText = "Downloading update...";
        try
        {
            await _updateService.DownloadAndApplyUpdateAsync(
                percent => Dispatcher.UIThread.Post(() => UpdateStatusText = $"Downloading update... {percent}%"))
                .ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.InstallUpdateAsync", ex);
            UpdateStatusText = AppUpdateService.FormatUpdateError(ex);
            IsInstallingUpdate = false;
        }
    }

    [RelayCommand]
    private void RequestResetSettings()
    {
        OpenConfirmation(
            title: "Reset Settings",
            message: "Reset appearance, library, and reader preferences to defaults? Your library folders and reading progress will not be affected.",
            confirmLabel: "Reset to Defaults",
            isDestructive: true,
            onConfirm: () =>
            {
                AppSettings defaults = _settingsService.ResetToDefaults();
                _themeService.ApplyAppearance(
                    defaults.ThemeMode,
                    defaults.AccentHex,
                    defaults.IsAdaptiveCoverTintEnabled,
                    defaults.IsGlassTransparencyEnabled,
                    defaults.IsAmbientTintEnabled);
                return Task.CompletedTask;
            });
    }

    [RelayCommand]
    private void OpenGitHubRepo() => OpenExternalUrl(AppUpdateService.RepositoryUrl);

    [RelayCommand]
    private void OpenReleaseNotes() => OpenExternalUrl($"{AppUpdateService.RepositoryUrl}/releases");

    [RelayCommand]
    private void OpenLicensesDialog() => IsLicensesDialogOpen = true;

    [RelayCommand]
    private void CloseLicensesDialog() => IsLicensesDialogOpen = false;

    [RelayCommand]
    private async Task ConfirmDialogAsync()
    {
        Func<Task>? action = _pendingConfirmationAction;
        CloseConfirmation();

        if (action is not null)
        {
            await action().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private void CancelDialog() => CloseConfirmation();

    public async Task RefreshCoverCacheSizeAsync()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            long bytes = await _orchestrator
                .CalculateCoverCacheSizeBytesAsync(_cachePathProvider.CoverCacheDirectory)
                .ConfigureAwait(true);
            if (!_disposed)
            {
                CoverCacheSizeLabel = FormatByteSize(bytes);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.RefreshCoverCacheSizeAsync", ex);
            if (!_disposed)
            {
                CoverCacheSizeLabel = "Unavailable";
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancellationTokenSource? pixivCts = Interlocked.Exchange(ref _pixivCheckCts, null);
        pixivCts?.Cancel();
        pixivCts?.Dispose();
        _themeService.ThemeChanged -= OnThemeChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        _orchestrator.ScanStateChanged -= OnScanStateChanged;
    }

    private async Task ExecuteRestoreBackupAsync(string sourcePath)
    {
        IsStorageBusy = true;
        StorageStatusText = "Restoring database backup...";
        try
        {
            await _orchestrator.RestoreDatabaseBackupAsync(sourcePath).ConfigureAwait(true);
            StorageStatusText = "Database restored and library refreshed.";
            DatabaseStatus = "Ready (SQLite WAL mode active)";
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.ExecuteRestoreBackupAsync", ex, $"Source={sourcePath}");
            StorageStatusText = $"Restore failed: {ex.Message}";
        }
        finally
        {
            IsStorageBusy = false;
        }
    }

    private void OpenConfirmation(
        string title,
        string message,
        string confirmLabel,
        Func<Task> onConfirm,
        bool isDestructive = false)
    {
        ConfirmationTitle = title;
        ConfirmationMessage = message;
        ConfirmationConfirmLabel = confirmLabel;
        IsConfirmationDestructive = isDestructive;
        _pendingConfirmationAction = onConfirm;
        IsConfirmationOpen = true;
    }

    private void CloseConfirmation()
    {
        IsConfirmationOpen = false;
        IsConfirmationDestructive = false;
        _pendingConfirmationAction = null;
    }

    private static void OpenExternalUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.OpenExternalUrl", ex, $"Url={url}");
        }
    }

    private void OpenDirectoryInExplorer(string directoryPath)
    {
        try
        {
            Directory.CreateDirectory(directoryPath);
            Process.Start(new ProcessStartInfo
            {
                FileName = directoryPath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.OpenDirectoryInExplorer", ex, $"Path={directoryPath}");
            StorageStatusText = $"Could not open folder: {ex.Message}";
        }
    }

    private void OnThemeChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(SyncFromServices);

    private void OnSettingsChanged(object? sender, AppSettings settings) =>
        Dispatcher.UIThread.Post(SyncFromServices);

    private void OnScanStateChanged(object? sender, LibraryScanStateChangedEventArgs e) =>
        Dispatcher.UIThread.Post(() => IsScanning = e.IsScanning);

    private void SyncFromServices()
    {
        if (_disposed)
        {
            return;
        }

        AppSettings s = _settingsService.Current;
        _isSyncing = true;
        try
        {
            SelectedThemePreference = _themeService.Preference;
            IsAdaptiveCoverTintEnabled = _themeService.IsAdaptiveCoverTintEnabled;
            IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;
            IsAmbientTintEnabled = _themeService.IsAmbientTintEnabled;
            StartMaximized = s.StartMaximized;
            StartDirectlyInLastReading = s.StartDirectlyInLastReading;
            StartInLastReadingLibraryOnly = s.StartInLastReadingLibraryOnly;

            bool isDark = _themeService.IsDarkTheme;
            foreach (AccentSwatchViewModel swatch in AccentSwatches)
            {
                swatch.UpdateThemeVariant(isDark);
                swatch.IsSelected = string.Equals(
                    swatch.Hex,
                    _themeService.GlobalAccentHex,
                    StringComparison.OrdinalIgnoreCase);
            }

            AutoScanOnStartup = s.AutoScanOnStartup;
            SelectedDefaultSort = DefaultSortOptions.FirstOrDefault(o => o.Value == s.DefaultSort) ?? DefaultSortOptions[0];

            SelectedDefaultReadingMode = FindOption(ReadingModeOptions, s.DefaultReadingMode);
            SelectedDefaultReadingDirection = FindOption(ReadingDirectionOptions, s.DefaultReadingDirection);
            DefaultOffsetFirstPage = s.DefaultOffsetFirstPage;
            SelectedDefaultFitMode = FindOption(FitModeOptions, s.DefaultFitMode);
            SelectedDefaultReaderBackground = FindOption(ReaderBackgroundOptions, s.DefaultReaderBackground);
            SelectedDefaultChapterTransition = FindOption(ChapterTransitionOptions, s.DefaultChapterTransition);
            IsHudAutoHideEnabled = s.IsHudAutoHideEnabled;
            DefaultAutoCropWhiteMargins = s.DefaultAutoCropWhiteMargins;
            StartReadingInFullscreen = s.StartReadingInFullscreen;

            int ramIdx = Array.IndexOf(AppSettings.SupportedRamCacheLimitsMb, s.ReaderRamCacheLimitMb);
            RamCacheLimitIndex = ramIdx >= 0 ? ramIdx : 1;
            OnPropertyChanged(nameof(RamCacheLimitLabel));
            AutoCheckUpdatesOnStartup = s.AutoCheckUpdatesOnStartup;

            PixivRefreshToken = s.PixivRefreshToken;
            PixivReadingQuality = s.PixivReadingQuality;
            PixivPreloadNextPages = s.PixivPreloadNextPages;
            if (!string.IsNullOrWhiteSpace(_pixivAuthService.CurrentUserName) && !string.IsNullOrWhiteSpace(s.PixivRefreshToken))
            {
                IsPixivAuthSuccess = true;
                IsPixivAuthError = false;
                PixivAuthStatusText = $"Logged in as {_pixivAuthService.CurrentUserName}";
            }
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private static SettingsOptionItem<T> FindOption<T>(IReadOnlyList<SettingsOptionItem<T>> options, T value) =>
        options.FirstOrDefault(o => EqualityComparer<T>.Default.Equals(o.Value, value)) ?? options[0];

    private static string FormatByteSize(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        double kb = bytes / 1024.0;
        if (kb < 1024.0)
        {
            return $"{kb:0.0} KB";
        }

        double mb = kb / 1024.0;
        if (mb < 1024.0)
        {
            return $"{mb:0.1} MB";
        }

        double gb = mb / 1024.0;
        return $"{gb:0.2} GB";
    }
}
