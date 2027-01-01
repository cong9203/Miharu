using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Abstractions;
using Miharu.Core.Downloads;
using Miharu.Core.Formatting;
using Miharu.Core.MangaDex;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Reader;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Downloads;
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
    OnlineSources,
    Downloader,
    StorageAndBackup,
    KeyboardShortcuts,
    About
}

public enum UpdateCheckButtonPhase
{
    Idle = 0,
    Checking = 1,
    UpToDate = 2,
    DevBuild = 3,
    Failed = 4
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
    private readonly IAppUpdateService _updateService;
    private readonly IPixivAuthService _pixivAuthService;
    private readonly PixivDataSyncBus _pixivSyncBus;
    private readonly IGalleryDlToolManager _galleryDlToolManager;
    private readonly DownloadQueueService _downloadQueueService;
    private readonly IFileAssociationService _fileAssociationService;

    private CancellationTokenSource? _pixivCheckCts;
    private CancellationTokenSource? _galleryDlCts;
    private DispatcherTimer? _updatePhaseResetTimer;
    private int _updatePhaseResetGeneration;
    private int _scheduledUpdateResetGeneration;
    private int _releaseNotesFetchGeneration;
    private string _activeReleaseNotesGitHubUrl = $"{AppUpdateService.RepositoryUrl}/releases";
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
    private bool _autoWatchLibraryFolders = true;

    [ObservableProperty]
    private bool _syncMetadataToComicInfoXml;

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
    private SettingsOptionItem<PageTransitionMode> _selectedDefaultPageTransition;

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
    private bool _isDownloadingUpdate;

    [ObservableProperty]
    private bool _isUpdateDownloaded;

    [ObservableProperty]
    private double _updateDownloadProgress;

    [ObservableProperty]
    private string _updateDownloadPercentText = "0%";

    [ObservableProperty]
    private bool _hasPendingUpdate;

    [ObservableProperty]
    private string? _pendingUpdateVersion;

    [ObservableProperty]
    private string? _pendingUpdateNotesMarkdown;

    [ObservableProperty]
    private string _updateDownloadErrorText = string.Empty;

    [ObservableProperty]
    private string _updateStatusText = string.Empty;

    [ObservableProperty]
    private UpdateCheckButtonPhase _updateCheckPhase = UpdateCheckButtonPhase.Idle;

    [ObservableProperty]
    private string _updateCheckTooltip = "Check GitHub Releases for updates";

    // Online Sources — Sidebar Visibility
    [ObservableProperty]
    private bool _showPixivInSidebar = true;

    [ObservableProperty]
    private bool _showMangaDexInSidebar = true;

    // Online Sources — Pixiv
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

    // Online Sources — MangaDex
    [ObservableProperty]
    private bool _isMangaDexLangAll;

    [ObservableProperty]
    private bool _isMangaDexLangEn = true;

    [ObservableProperty]
    private bool _isMangaDexLangVi = true;

    [ObservableProperty]
    private bool _isMangaDexLangJa;

    [ObservableProperty]
    private bool _isMangaDexLangKo;

    [ObservableProperty]
    private bool _isMangaDexLangZh;

    [ObservableProperty]
    private bool _isMangaDexRatingSafe = true;

    [ObservableProperty]
    private bool _isMangaDexRatingSuggestive = true;

    [ObservableProperty]
    private bool _isMangaDexRatingErotica;

    [ObservableProperty]
    private bool _isMangaDexRatingPornographic;

    [ObservableProperty]
    private MangaDexReadingQuality _mangaDexReadingQuality = MangaDexReadingQuality.Original;

    [ObservableProperty]
    private double _mangaDexPreloadNextPages = 2.0;

    [ObservableProperty]
    private bool _mangaDexAutoDownloadUpdates = true;

    // Downloader — Location, gallery-dl.exe Manager, General Options & Per-Source Rules
    [ObservableProperty]
    private string _downloadDirectory = AppSettings.GetDefaultDownloadDirectory();

    [ObservableProperty]
    private GalleryDlInstallState _galleryDlState = GalleryDlInstallState.NotInstalled;

    [ObservableProperty]
    private string _galleryDlVersionLabel = "Not installed";

    [ObservableProperty]
    private string _galleryDlLatestVersionLabel = string.Empty;

    [ObservableProperty]
    private string _galleryDlStatusMessage = string.Empty;

    [ObservableProperty]
    private bool _isGalleryDlError;

    [ObservableProperty]
    private bool _isGalleryDlBusy;

    [ObservableProperty]
    private bool _isGalleryDlDownloading;

    [ObservableProperty]
    private double _galleryDlDownloadProgress;

    [ObservableProperty]
    private SettingsOptionItem<DownloadFileNamingFormat> _selectedDownloadFileNamingFormat;

    [ObservableProperty]
    private bool _downloadGenerateComicInfoXml = true;

    [ObservableProperty]
    private SettingsOptionItem<int> _selectedMaxConcurrentDownloads;

    [ObservableProperty]
    private SettingsOptionItem<DownloadOutputFormat> _selectedPixivOutputFormat;

    [ObservableProperty]
    private string _pixivSubfolderPattern = DownloadPathTemplateResolver.DefaultPixivPattern;

    [ObservableProperty]
    private SettingsOptionItem<DownloadOutputFormat> _selectedMangaDexOutputFormat;

    [ObservableProperty]
    private string _mangaDexSubfolderPattern = DownloadPathTemplateResolver.DefaultMangaDexPattern;

    [ObservableProperty]
    private SettingsOptionItem<DownloadOutputFormat> _selectedHitomiOutputFormat;

    [ObservableProperty]
    private string _hitomiSubfolderPattern = DownloadPathTemplateResolver.DefaultHitomiPattern;

    [ObservableProperty]
    private SettingsOptionItem<DownloadOutputFormat> _selectedOtherOutputFormat;

    [ObservableProperty]
    private string _otherSubfolderPattern = DownloadPathTemplateResolver.DefaultOtherPattern;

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

    // In-view Release Notes Viewer Overlay
    [ObservableProperty]
    private bool _isReleaseNotesDialogOpen;

    [ObservableProperty]
    private bool _isLoadingReleaseNotes;

    [ObservableProperty]
    private string _releaseNotesDialogTitle = "Release Notes";

    [ObservableProperty]
    private string _releaseNotesDialogSubtitle = string.Empty;

    [ObservableProperty]
    private string _releaseNotesFallbackMessage = string.Empty;

    public ObservableCollection<ChangelogRelease> DisplayedChangelogReleases { get; } = [];

    // File Associations (HKCU per-user registration, Windows only)
    private bool _isSyncingFileAssociations;

    [ObservableProperty]
    private bool _isFileAssociationsRegistered;

    [ObservableProperty]
    private string _fileAssociationStatusText = string.Empty;

    [ObservableProperty]
    private string _fileAssociationFeedbackText = string.Empty;

    [ObservableProperty]
    private bool _isFileAssociationFeedbackVisible;

    [ObservableProperty]
    private bool _isFileAssociationFeedbackError;

    public bool IsFileAssociationsSupported => _fileAssociationService.IsSupported;

    public SettingsViewModel(
        AppSettingsService settingsService,
        ThemeService themeService,
        DefaultDatabasePathProvider databasePathProvider,
        DefaultCachePathProvider cachePathProvider,
        LibraryOrchestrator orchestrator,
        AsyncCoverImageLoader coverLoader,
        IFolderPickerService folderPicker,
        IAppUpdateService updateService,
        IPixivAuthService pixivAuthService,
        PixivDataSyncBus pixivSyncBus,
        IGalleryDlToolManager galleryDlToolManager,
        DownloadQueueService downloadQueueService,
        IFileAssociationService fileAssociationService)
        : base(
            NavSection.Settings,
            "Settings",
            "Customize appearance, library, reader, Pixiv, downloader, and storage.")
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
        ArgumentNullException.ThrowIfNull(galleryDlToolManager);
        ArgumentNullException.ThrowIfNull(downloadQueueService);
        ArgumentNullException.ThrowIfNull(fileAssociationService);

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
        _galleryDlToolManager = galleryDlToolManager;
        _downloadQueueService = downloadQueueService;
        _fileAssociationService = fileAssociationService;

        RefreshFileAssociationStatus();

        AppVersionLabel = updateService.CurrentVersionLabel;
        StorageModeLabel = databasePathProvider.Mode.ToString();
        _updateStatusText = updateService.IsInstalled
            ? "Check GitHub Releases for newer versions."
            : "Unpacked/development build (auto-updates activate in installed releases).";

        Categories =
        [
            new SettingsCategoryItemViewModel(SettingsCategory.General, "General", MiharuIconKind.SlidersHorizontal, new RelayCommand(() => SelectCategory(SettingsCategory.General))) { IsSelected = true },
            new SettingsCategoryItemViewModel(SettingsCategory.LibraryAndReader, "Library & Reader", MiharuIconKind.BookOpenText, new RelayCommand(() => SelectCategory(SettingsCategory.LibraryAndReader))),
            new SettingsCategoryItemViewModel(SettingsCategory.OnlineSources, "Online Sources", MiharuIconKind.Globe, new RelayCommand(() => SelectCategory(SettingsCategory.OnlineSources))),
            new SettingsCategoryItemViewModel(SettingsCategory.Downloader, "Downloader", MiharuIconKind.DownloadSimple, new RelayCommand(() => SelectCategory(SettingsCategory.Downloader))),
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
            new SettingsOptionItem<FitMode>(FitMode.FitPage, "Fit Best"),
            new SettingsOptionItem<FitMode>(FitMode.Original, "Original")
        ];

        ReaderBackgroundOptions =
        [
            new SettingsOptionItem<ReaderBackgroundTone>(ReaderBackgroundTone.Theme, "Theme"),
            new SettingsOptionItem<ReaderBackgroundTone>(ReaderBackgroundTone.Dark, "Dark"),
            new SettingsOptionItem<ReaderBackgroundTone>(ReaderBackgroundTone.PureBlack, "Pure Black")
        ];

        ChapterTransitionOptions =
        [
            new SettingsOptionItem<ChapterTransitionMode>(ChapterTransitionMode.Interstitial, "Chapter Break Screen"),
            new SettingsOptionItem<ChapterTransitionMode>(ChapterTransitionMode.Seamless, "Seamless")
        ];

        PageTransitionOptions =
        [
            new SettingsOptionItem<PageTransitionMode>(PageTransitionMode.Default, "Default"),
            new SettingsOptionItem<PageTransitionMode>(PageTransitionMode.Smooth, "Smooth")
        ];

        DownloadFileNamingOptions =
        [
            new SettingsOptionItem<DownloadFileNamingFormat>(DownloadFileNamingFormat.Original, "Original"),
            new SettingsOptionItem<DownloadFileNamingFormat>(DownloadFileNamingFormat.Number, "Number (001.jpg)"),
            new SettingsOptionItem<DownloadFileNamingFormat>(DownloadFileNamingFormat.NumberPlusOriginal, "Number + Original (001 - name.jpg)")
        ];

        DownloadOutputFormatOptions =
        [
            new SettingsOptionItem<DownloadOutputFormat>(DownloadOutputFormat.NoCompression, "No Compression"),
            new SettingsOptionItem<DownloadOutputFormat>(DownloadOutputFormat.Zip, "ZIP"),
            new SettingsOptionItem<DownloadOutputFormat>(DownloadOutputFormat.Cbz, "CBZ")
        ];

        MaxConcurrentDownloadOptions = AppSettings.SupportedConcurrentDownloadCounts
            .Select(static n => new SettingsOptionItem<int>(n, n.ToString(CultureInfo.InvariantCulture)))
            .ToArray();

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
            new("T", "Toggle page thumbnail strip"),
            new("Esc", "Close menu, strip, fullscreen, or reader")
        ];

        ThirdPartyLicenses =
        [
            new("Avalonia UI", "MIT", "Cross-platform .NET UI framework powering Miharu's Zero-Theme desktop interface."),
            new("SkiaSharp", "MIT", "2D graphics engine used for zero-copy manga page rendering and cover processing."),
            new("Microsoft.Data.Sqlite", "MIT", "Embedded SQLite persistence for library, Pixiv, MangaDex, download queue, and reader settings."),
            new("CommunityToolkit.Mvvm", "MIT", "Source-generated MVVM observables and relay commands."),
            new("Velopack", "MIT", "Desktop packaging and GitHub Releases auto-update framework."),
            new("SharpCompress", "MIT", "Pure C# decompression engine for CBR (RAR/RAR5) and CB7 (7-Zip) comic archives."),
            new("PDFium", "Apache-2.0 / BSD-3-Clause", "Open-source PDF rendering engine (via bblanchon/pdfium-binaries) for high-DPI PDF pages."),
            new("Phosphor Icons", "MIT", "Official Bold and Fill SVG icon geometry rendered via MiharuIcon."),
            new("Inter Font", "SIL OFL 1.1", "Embedded UI typeface (v4.1) by Rasmus Andersson and The Inter Project Authors."),
            new("gallery-dl (External Tool)", "GPL-2.0", "Optional on-demand sidecar downloaded directly from https://codeberg.org/mikf/gallery-dl (never bundled).")
        ];

        _selectedThemePreference = _themeService.Preference;
        _selectedDefaultSort = DefaultSortOptions[0];
        _selectedDefaultReadingMode = ReadingModeOptions[0];
        _selectedDefaultReadingDirection = ReadingDirectionOptions[0];
        _selectedDefaultFitMode = FitModeOptions[0];
        _selectedDefaultReaderBackground = ReaderBackgroundOptions[1];
        _selectedDefaultChapterTransition = ChapterTransitionOptions[0];
        _selectedDefaultPageTransition = PageTransitionOptions[0];
        _ramCacheLimitIndex = 1.0;

        _selectedDownloadFileNamingFormat = DownloadFileNamingOptions[1];
        _selectedMaxConcurrentDownloads = MaxConcurrentDownloadOptions[1];
        _selectedPixivOutputFormat = DownloadOutputFormatOptions[0];
        _selectedMangaDexOutputFormat = DownloadOutputFormatOptions[2];
        _selectedHitomiOutputFormat = DownloadOutputFormatOptions[2];
        _selectedOtherOutputFormat = DownloadOutputFormatOptions[0];

        SyncFromServices();
        ApplyGalleryDlQuickStatus();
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
    public IReadOnlyList<SettingsOptionItem<PageTransitionMode>> PageTransitionOptions { get; }
    public IReadOnlyList<SettingsOptionItem<DownloadFileNamingFormat>> DownloadFileNamingOptions { get; }
    public IReadOnlyList<SettingsOptionItem<DownloadOutputFormat>> DownloadOutputFormatOptions { get; }
    public IReadOnlyList<SettingsOptionItem<int>> MaxConcurrentDownloadOptions { get; }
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
    public bool IsOnlineSourcesSelected => SelectedCategory == SettingsCategory.OnlineSources;
    public bool IsDownloaderSelected => SelectedCategory == SettingsCategory.Downloader;
    public bool IsStorageAndBackupSelected => SelectedCategory == SettingsCategory.StorageAndBackup;
    public bool IsKeyboardShortcutsSelected => SelectedCategory == SettingsCategory.KeyboardShortcuts;
    public bool IsAboutSelected => SelectedCategory == SettingsCategory.About;

    public string SelectedCategoryTitle => SelectedCategory switch
    {
        SettingsCategory.LibraryAndReader => "Library & Reader",
        SettingsCategory.OnlineSources => "Online Sources",
        SettingsCategory.Downloader => "Downloader",
        SettingsCategory.StorageAndBackup => "Storage & Backup",
        SettingsCategory.KeyboardShortcuts => "Keyboard Shortcuts",
        SettingsCategory.About => "About",
        _ => "General"
    };

    public bool IsGalleryDlInstalledUpToDate => GalleryDlState == GalleryDlInstallState.UpToDate;
    public bool IsGalleryDlUpdateAvailable => GalleryDlState == GalleryDlInstallState.UpdateAvailable;
    public bool IsGalleryDlNotInstalled => GalleryDlState == GalleryDlInstallState.NotInstalled;
    public bool HasGalleryDlLatestVersion => !string.IsNullOrWhiteSpace(GalleryDlLatestVersionLabel);
    public bool HasGalleryDlStatusMessage => !string.IsNullOrWhiteSpace(GalleryDlStatusMessage);
    public bool ShowGalleryDlPrimaryInstallButton => GalleryDlState != GalleryDlInstallState.UpToDate;
    public string GalleryDlPrimaryActionLabel => GalleryDlState == GalleryDlInstallState.UpdateAvailable ? "Update" : "Download";
    public string GalleryDlDownloadProgressLabel =>
        string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Round(GalleryDlDownloadProgress)}%");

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

    public bool IsMangaDexDataSaverQuality => MangaDexReadingQuality == MangaDexReadingQuality.DataSaver;
    public bool IsMangaDexOriginalQuality => MangaDexReadingQuality == MangaDexReadingQuality.Original;
    public string MangaDexPreloadValueLabel
    {
        get
        {
            int count = MangaDexPreloadHelper.ClampPreloadCount((int)Math.Round(MangaDexPreloadNextPages));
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
    public bool ShowCheckForUpdatesButton => !HasPendingUpdate;
    public bool ShowUpdateAvailableBanner => HasPendingUpdate && !IsDownloadingUpdate && !IsUpdateDownloaded;
    public bool ShowDownloadUpdateButton => HasPendingUpdate && !IsDownloadingUpdate && !IsUpdateDownloaded;
    public bool ShowDownloadingUpdateButton => HasPendingUpdate && IsDownloadingUpdate;
    public bool ShowInstallUpdateButton => HasPendingUpdate && IsUpdateDownloaded && !IsDownloadingUpdate;
    public bool CanDownloadUpdate => HasPendingUpdate && !IsDownloadingUpdate && !IsUpdateDownloaded;
    public bool CanInstallUpdate => HasPendingUpdate && IsUpdateDownloaded && !IsDownloadingUpdate;
    public bool HasUpdateDownloadError => !string.IsNullOrWhiteSpace(UpdateDownloadErrorText);
    public string UpdateBannerHeadline => string.IsNullOrWhiteSpace(PendingUpdateVersion)
        ? "Update available"
        : $"Update available: {PendingUpdateVersion}";
    public bool HasDisplayedChangelogReleases => DisplayedChangelogReleases.Count > 0;
    public bool ShowReleaseNotesFallback => !IsLoadingReleaseNotes &&
                                            DisplayedChangelogReleases.Count == 0 &&
                                            !string.IsNullOrWhiteSpace(ReleaseNotesFallbackMessage);
    public bool IsUpdateButtonIdle => UpdateCheckPhase == UpdateCheckButtonPhase.Idle;
    public bool IsUpdateButtonChecking => UpdateCheckPhase == UpdateCheckButtonPhase.Checking;
    public bool IsUpdateButtonUpToDate => UpdateCheckPhase == UpdateCheckButtonPhase.UpToDate;
    public bool IsUpdateButtonDevBuild => UpdateCheckPhase == UpdateCheckButtonPhase.DevBuild;
    public bool IsUpdateButtonFailed => UpdateCheckPhase == UpdateCheckButtonPhase.Failed;
    public bool IsUpdateButtonSuccessState => UpdateCheckPhase == UpdateCheckButtonPhase.UpToDate;
    public bool IsUpdateButtonErrorState => UpdateCheckPhase == UpdateCheckButtonPhase.Failed;

    partial void OnSelectedCategoryChanged(SettingsCategory value)
    {
        foreach (SettingsCategoryItemViewModel item in Categories)
        {
            item.IsSelected = item.Category == value;
        }

        OnPropertyChanged(nameof(IsGeneralSelected));
        OnPropertyChanged(nameof(IsLibraryAndReaderSelected));
        OnPropertyChanged(nameof(IsOnlineSourcesSelected));
        OnPropertyChanged(nameof(IsDownloaderSelected));
        OnPropertyChanged(nameof(IsStorageAndBackupSelected));
        OnPropertyChanged(nameof(IsKeyboardShortcutsSelected));
        OnPropertyChanged(nameof(IsAboutSelected));
        OnPropertyChanged(nameof(SelectedCategoryTitle));

        if (value == SettingsCategory.StorageAndBackup)
        {
            _ = RefreshCoverCacheSizeAsync();
        }
        else if (value == SettingsCategory.Downloader)
        {
            ApplyGalleryDlQuickStatus();
            _ = RefreshGalleryDlInstalledStatusAsync();
        }
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);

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
        else if (SelectedCategory == SettingsCategory.Downloader)
        {
            ApplyGalleryDlQuickStatus();
            _ = RefreshGalleryDlInstalledStatusAsync();
        }
    }

    [RelayCommand]
    private void SelectCategory(SettingsCategory category) => SelectedCategory = category;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelUpdatePhaseResetTimer();
        _updatePhaseResetTimer = null;
        CancellationTokenSource? pixivCts = Interlocked.Exchange(ref _pixivCheckCts, null);
        pixivCts?.Cancel();
        pixivCts?.Dispose();
        CancellationTokenSource? gdlCts = Interlocked.Exchange(ref _galleryDlCts, null);
        gdlCts?.Cancel();
        gdlCts?.Dispose();
        _themeService.ThemeChanged -= OnThemeChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        _orchestrator.ScanStateChanged -= OnScanStateChanged;
    }

    private static void OpenExternalUrl(string url) =>
        DesktopShellLauncher.TryOpenExternalUrl(url, "SettingsViewModel.OpenExternalUrl");

    private void OpenDirectoryInExplorer(string directoryPath)
    {
        if (!DesktopShellLauncher.TryOpenInExplorer(
                directoryPath,
                "SettingsViewModel.OpenDirectoryInExplorer",
                createIfMissingDirectory: true))
        {
            StorageStatusText = "Could not open folder.";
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
            AutoWatchLibraryFolders = s.AutoWatchLibraryFolders;
            SyncMetadataToComicInfoXml = s.SyncMetadataToComicInfoXml;
            SelectedDefaultSort = DefaultSortOptions.FirstOrDefault(o => o.Value == s.DefaultSort) ?? DefaultSortOptions[0];

            SelectedDefaultReadingMode = FindOption(ReadingModeOptions, s.DefaultReadingMode);
            SelectedDefaultReadingDirection = FindOption(ReadingDirectionOptions, s.DefaultReadingDirection);
            DefaultOffsetFirstPage = s.DefaultOffsetFirstPage;
            SelectedDefaultFitMode = FindOption(FitModeOptions, s.DefaultFitMode);
            SelectedDefaultReaderBackground = FindOption(ReaderBackgroundOptions, s.DefaultReaderBackground);
            SelectedDefaultChapterTransition = FindOption(ChapterTransitionOptions, s.DefaultChapterTransition);
            SelectedDefaultPageTransition = FindOption(PageTransitionOptions, s.DefaultPageTransition);
            IsHudAutoHideEnabled = s.IsHudAutoHideEnabled;
            DefaultAutoCropWhiteMargins = s.DefaultAutoCropWhiteMargins;
            StartReadingInFullscreen = s.StartReadingInFullscreen;

            int ramIdx = Array.IndexOf(AppSettings.SupportedRamCacheLimitsMb, s.ReaderRamCacheLimitMb);
            RamCacheLimitIndex = ramIdx >= 0 ? ramIdx : 1;
            OnPropertyChanged(nameof(RamCacheLimitLabel));
            AutoCheckUpdatesOnStartup = s.AutoCheckUpdatesOnStartup;

            ShowPixivInSidebar = s.ShowPixivInSidebar;
            ShowMangaDexInSidebar = s.ShowMangaDexInSidebar;

            PixivRefreshToken = s.PixivRefreshToken;
            PixivReadingQuality = s.PixivReadingQuality;
            PixivPreloadNextPages = s.PixivPreloadNextPages;
            if (!string.IsNullOrWhiteSpace(_pixivAuthService.CurrentUserName) && !string.IsNullOrWhiteSpace(s.PixivRefreshToken))
            {
                IsPixivAuthSuccess = true;
                IsPixivAuthError = false;
                PixivAuthStatusText = $"Logged in as {_pixivAuthService.CurrentUserName}";
            }

            SyncMangaDexLanguageToggles(s.MangaDexChapterLanguages);
            SyncMangaDexRatingToggles(s.MangaDexContentRatings);
            MangaDexReadingQuality = s.MangaDexReadingQuality;
            MangaDexPreloadNextPages = s.MangaDexPreloadNextPages;
            MangaDexAutoDownloadUpdates = s.MangaDexAutoDownloadUpdates;
            OnPropertyChanged(nameof(MangaDexPreloadValueLabel));

            DownloadDirectory = s.DownloadDirectory;
            SelectedDownloadFileNamingFormat = FindOption(DownloadFileNamingOptions, s.DownloadFileNamingFormat);
            DownloadGenerateComicInfoXml = s.DownloadGenerateComicInfoXml;
            SelectedMaxConcurrentDownloads = FindOption(MaxConcurrentDownloadOptions, s.DownloadMaxConcurrent);

            SelectedPixivOutputFormat = FindOption(DownloadOutputFormatOptions, s.PixivDownloadRule.OutputFormat);
            PixivSubfolderPattern = s.PixivDownloadRule.SubfolderPattern;
            SelectedMangaDexOutputFormat = FindOption(DownloadOutputFormatOptions, s.MangaDexDownloadRule.OutputFormat);
            MangaDexSubfolderPattern = s.MangaDexDownloadRule.SubfolderPattern;
            SelectedHitomiOutputFormat = FindOption(DownloadOutputFormatOptions, s.HitomiDownloadRule.OutputFormat);
            HitomiSubfolderPattern = s.HitomiDownloadRule.SubfolderPattern;
            SelectedOtherOutputFormat = FindOption(DownloadOutputFormatOptions, s.OtherDownloadRule.OutputFormat);
            OtherSubfolderPattern = s.OtherDownloadRule.SubfolderPattern;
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
