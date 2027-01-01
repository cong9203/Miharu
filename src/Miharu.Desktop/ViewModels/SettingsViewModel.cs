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

    partial void OnIsCheckingUpdatesChanged(bool value)
    {
        CheckForUpdatesCommand.NotifyCanExecuteChanged();
    }

    partial void OnUpdateCheckPhaseChanged(UpdateCheckButtonPhase value)
    {
        OnPropertyChanged(nameof(IsUpdateButtonIdle));
        OnPropertyChanged(nameof(IsUpdateButtonChecking));
        OnPropertyChanged(nameof(IsUpdateButtonUpToDate));
        OnPropertyChanged(nameof(IsUpdateButtonDevBuild));
        OnPropertyChanged(nameof(IsUpdateButtonFailed));
        OnPropertyChanged(nameof(IsUpdateButtonSuccessState));
        OnPropertyChanged(nameof(IsUpdateButtonErrorState));
    }

    partial void OnIsDownloadingUpdateChanged(bool value)
    {
        NotifyUpdateButtonStates();
    }

    partial void OnIsUpdateDownloadedChanged(bool value)
    {
        NotifyUpdateButtonStates();
    }

    partial void OnHasPendingUpdateChanged(bool value)
    {
        NotifyUpdateButtonStates();
    }

    partial void OnPendingUpdateVersionChanged(string? value)
    {
        OnPropertyChanged(nameof(UpdateBannerHeadline));
    }

    partial void OnUpdateDownloadErrorTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasUpdateDownloadError));
    }

    partial void OnIsLoadingReleaseNotesChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowReleaseNotesFallback));
    }

    partial void OnReleaseNotesFallbackMessageChanged(string value)
    {
        OnPropertyChanged(nameof(ShowReleaseNotesFallback));
    }

    private void NotifyUpdateButtonStates()
    {
        OnPropertyChanged(nameof(ShowCheckForUpdatesButton));
        OnPropertyChanged(nameof(ShowUpdateAvailableBanner));
        OnPropertyChanged(nameof(ShowDownloadUpdateButton));
        OnPropertyChanged(nameof(ShowDownloadingUpdateButton));
        OnPropertyChanged(nameof(ShowInstallUpdateButton));
        OnPropertyChanged(nameof(CanDownloadUpdate));
        OnPropertyChanged(nameof(CanInstallUpdate));
        CheckForUpdatesCommand.NotifyCanExecuteChanged();
        DownloadUpdateCommand.NotifyCanExecuteChanged();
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

    partial void OnAutoWatchLibraryFoldersChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { AutoWatchLibraryFolders = value });
    }

    partial void OnSyncMetadataToComicInfoXmlChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { SyncMetadataToComicInfoXml = value });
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

    partial void OnSelectedDefaultPageTransitionChanged(SettingsOptionItem<PageTransitionMode> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultPageTransition = value.Value });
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

    partial void OnShowPixivInSidebarChanged(bool value)
    {
        if (!_isSyncing)
        {
            _settingsService.Update(s => s with { ShowPixivInSidebar = value });
        }
    }

    partial void OnShowMangaDexInSidebarChanged(bool value)
    {
        if (!_isSyncing)
        {
            _settingsService.Update(s => s with { ShowMangaDexInSidebar = value });
        }
    }

    partial void OnMangaDexReadingQualityChanged(MangaDexReadingQuality value)
    {
        OnPropertyChanged(nameof(IsMangaDexDataSaverQuality));
        OnPropertyChanged(nameof(IsMangaDexOriginalQuality));
        if (!_isSyncing)
        {
            _settingsService.Update(s => s with { MangaDexReadingQuality = value });
        }
    }

    partial void OnMangaDexPreloadNextPagesChanged(double value)
    {
        int clamped = MangaDexPreloadHelper.ClampPreloadCount((int)Math.Round(value));
        if (Math.Abs(value - clamped) > 0.001)
        {
            MangaDexPreloadNextPages = clamped;
            return;
        }

        OnPropertyChanged(nameof(MangaDexPreloadValueLabel));
        if (!_isSyncing)
        {
            _settingsService.Update(s => s with { MangaDexPreloadNextPages = clamped });
        }
    }

    partial void OnMangaDexAutoDownloadUpdatesChanged(bool value)
    {
        if (!_isSyncing)
        {
            _settingsService.Update(s => s with { MangaDexAutoDownloadUpdates = value });
        }
    }

    [RelayCommand]
    private void SelectMangaDexDataSaverQuality() => MangaDexReadingQuality = MangaDexReadingQuality.DataSaver;

    [RelayCommand]
    private void SelectMangaDexOriginalQuality() => MangaDexReadingQuality = MangaDexReadingQuality.Original;

    [RelayCommand]
    private void ToggleMangaDexLanguage(string? code)
    {
        if (string.Equals(code, "all", StringComparison.OrdinalIgnoreCase))
        {
            ApplyMangaDexLanguages([]);
            return;
        }

        string normalized = MangaDexLanguage.NormalizeCode(code);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return;
        }

        var current = new List<string>(_settingsService.Current.MangaDexChapterLanguages);
        int idx = current.FindIndex(c => string.Equals(c, normalized, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            current.RemoveAt(idx);
        }
        else
        {
            current.Add(normalized);
        }

        ApplyMangaDexLanguages(current);
    }

    [RelayCommand]
    private void ToggleMangaDexContentRating(string? rating)
    {
        if (string.IsNullOrWhiteSpace(rating))
        {
            return;
        }

        string normalized = rating.Trim().ToLowerInvariant();
        var current = new List<string>(_settingsService.Current.MangaDexContentRatings);
        int idx = current.FindIndex(r => string.Equals(r, normalized, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            // Always keep at least one content rating selected.
            if (current.Count <= 1)
            {
                SyncMangaDexRatingToggles(current);
                return;
            }

            current.RemoveAt(idx);
        }
        else
        {
            current.Add(normalized);
        }

        string[] sanitized = MangaDexContentRating.SanitizeRatings(current);
        SyncMangaDexRatingToggles(sanitized);
        _settingsService.Update(s => s with { MangaDexContentRatings = sanitized });
    }

    private void ApplyMangaDexLanguages(IReadOnlyList<string> languages)
    {
        string[] sanitized = MangaDexLanguage.SanitizeCodes(languages, allowEmptyForAll: true);
        SyncMangaDexLanguageToggles(sanitized);
        _settingsService.Update(s => s with { MangaDexChapterLanguages = sanitized });
    }

    private void SyncMangaDexLanguageToggles(IReadOnlyList<string> languages)
    {
        bool prev = _isSyncing;
        _isSyncing = true;
        try
        {
            bool isAll = languages.Count == 0;
            IsMangaDexLangAll = isAll;
            IsMangaDexLangEn = !isAll && languages.Contains(MangaDexLanguage.English, StringComparer.OrdinalIgnoreCase);
            IsMangaDexLangVi = !isAll && languages.Contains(MangaDexLanguage.Vietnamese, StringComparer.OrdinalIgnoreCase);
            IsMangaDexLangJa = !isAll && languages.Contains(MangaDexLanguage.Japanese, StringComparer.OrdinalIgnoreCase);
            IsMangaDexLangKo = !isAll && languages.Contains(MangaDexLanguage.Korean, StringComparer.OrdinalIgnoreCase);
            IsMangaDexLangZh = !isAll && languages.Contains(MangaDexLanguage.Chinese, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            _isSyncing = prev;
        }
    }

    private void SyncMangaDexRatingToggles(IReadOnlyList<string> ratings)
    {
        bool prev = _isSyncing;
        _isSyncing = true;
        try
        {
            IsMangaDexRatingSafe = ratings.Contains(MangaDexContentRating.Safe, StringComparer.OrdinalIgnoreCase);
            IsMangaDexRatingSuggestive = ratings.Contains(MangaDexContentRating.Suggestive, StringComparer.OrdinalIgnoreCase);
            IsMangaDexRatingErotica = ratings.Contains(MangaDexContentRating.Erotica, StringComparer.OrdinalIgnoreCase);
            IsMangaDexRatingPornographic = ratings.Contains(MangaDexContentRating.Pornographic, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            _isSyncing = prev;
        }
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
        else if (SelectedCategory == SettingsCategory.Downloader)
        {
            ApplyGalleryDlQuickStatus();
            _ = RefreshGalleryDlInstalledStatusAsync();
        }
    }

    partial void OnGalleryDlStateChanged(GalleryDlInstallState value)
    {
        OnPropertyChanged(nameof(IsGalleryDlInstalledUpToDate));
        OnPropertyChanged(nameof(IsGalleryDlUpdateAvailable));
        OnPropertyChanged(nameof(IsGalleryDlNotInstalled));
        OnPropertyChanged(nameof(ShowGalleryDlPrimaryInstallButton));
        OnPropertyChanged(nameof(GalleryDlPrimaryActionLabel));
    }

    partial void OnGalleryDlLatestVersionLabelChanged(string value) =>
        OnPropertyChanged(nameof(HasGalleryDlLatestVersion));

    partial void OnGalleryDlStatusMessageChanged(string value) =>
        OnPropertyChanged(nameof(HasGalleryDlStatusMessage));

    partial void OnIsGalleryDlBusyChanged(bool value)
    {
        CheckGalleryDlCommand.NotifyCanExecuteChanged();
        DownloadOrUpdateGalleryDlCommand.NotifyCanExecuteChanged();
    }

    partial void OnGalleryDlDownloadProgressChanged(double value) =>
        OnPropertyChanged(nameof(GalleryDlDownloadProgressLabel));

    partial void OnSelectedDownloadFileNamingFormatChanged(SettingsOptionItem<DownloadFileNamingFormat> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DownloadFileNamingFormat = value.Value });
    }

    partial void OnDownloadGenerateComicInfoXmlChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { DownloadGenerateComicInfoXml = value });
    }

    partial void OnSelectedMaxConcurrentDownloadsChanged(SettingsOptionItem<int> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DownloadMaxConcurrent = value.Value });
        _downloadQueueService.NotifySettingsChanged();
    }

    partial void OnSelectedPixivOutputFormatChanged(SettingsOptionItem<DownloadOutputFormat> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { PixivDownloadRule = s.PixivDownloadRule with { OutputFormat = value.Value } });
    }

    partial void OnPixivSubfolderPatternChanged(string value)
    {
        if (_isSyncing || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        _settingsService.Update(s => s with { PixivDownloadRule = s.PixivDownloadRule with { SubfolderPattern = value.Trim() } });
    }

    partial void OnSelectedMangaDexOutputFormatChanged(SettingsOptionItem<DownloadOutputFormat> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { MangaDexDownloadRule = s.MangaDexDownloadRule with { OutputFormat = value.Value } });
    }

    partial void OnMangaDexSubfolderPatternChanged(string value)
    {
        if (_isSyncing || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        _settingsService.Update(s => s with { MangaDexDownloadRule = s.MangaDexDownloadRule with { SubfolderPattern = value.Trim() } });
    }

    partial void OnSelectedHitomiOutputFormatChanged(SettingsOptionItem<DownloadOutputFormat> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { HitomiDownloadRule = s.HitomiDownloadRule with { OutputFormat = value.Value } });
    }

    partial void OnHitomiSubfolderPatternChanged(string value)
    {
        if (_isSyncing || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        _settingsService.Update(s => s with { HitomiDownloadRule = s.HitomiDownloadRule with { SubfolderPattern = value.Trim() } });
    }

    partial void OnSelectedOtherOutputFormatChanged(SettingsOptionItem<DownloadOutputFormat> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { OtherDownloadRule = s.OtherDownloadRule with { OutputFormat = value.Value } });
    }

    partial void OnOtherSubfolderPatternChanged(string value)
    {
        if (_isSyncing || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        _settingsService.Update(s => s with { OtherDownloadRule = s.OtherDownloadRule with { SubfolderPattern = value.Trim() } });
    }

    [RelayCommand]
    private async Task BrowseDownloadDirectoryAsync()
    {
        string? folder = await _folderPicker.PickFolderAsync("Select Default Download Folder").ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        DownloadDirectory = folder;
        _settingsService.Update(s => s with { DownloadDirectory = folder });
    }

    [RelayCommand]
    private void OpenDownloadDirectory() => OpenDirectoryInExplorer(DownloadDirectory);

    [RelayCommand(CanExecute = nameof(CanRunGalleryDlAction))]
    private async Task CheckGalleryDlAsync()
    {
        CancellationTokenSource nextCts = ResetGalleryDlCts();
        CancellationToken ct = nextCts.Token;

        IsGalleryDlBusy = true;
        IsGalleryDlError = false;
        GalleryDlStatusMessage = "Checking Codeberg Releases for gallery-dl.exe...";

        try
        {
            GalleryDlToolStatus status = await _galleryDlToolManager.CheckLatestReleaseAsync(ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            ApplyGalleryDlStatus(status, isError: status.LatestVersion is null && status.StatusMessage.Contains("Unable", StringComparison.OrdinalIgnoreCase));
        }
        catch (OperationCanceledException)
        {
            // Superseded or disposed.
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.CheckGalleryDlAsync", ex);
            if (!_disposed)
            {
                IsGalleryDlError = true;
                GalleryDlStatusMessage = ex.Message;
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsGalleryDlBusy = false;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunGalleryDlAction))]
    private async Task DownloadOrUpdateGalleryDlAsync()
    {
        if (_downloadQueueService.HasActiveGalleryDlJobs())
        {
            IsGalleryDlError = true;
            GalleryDlStatusMessage = "Pause or wait for active Hitomi.la / gallery-dl downloads before updating gallery-dl.exe.";
            return;
        }

        CancellationTokenSource nextCts = ResetGalleryDlCts();
        CancellationToken ct = nextCts.Token;

        IsGalleryDlBusy = true;
        IsGalleryDlDownloading = true;
        IsGalleryDlError = false;
        GalleryDlDownloadProgress = 0;
        GalleryDlStatusMessage = "Downloading gallery-dl.exe from official mikf/gallery-dl Codeberg releases...";

        var progress = new Progress<double>(percent =>
        {
            if (!_disposed)
            {
                GalleryDlDownloadProgress = percent;
            }
        });

        try
        {
            GalleryDlToolStatus status = await _galleryDlToolManager
                .DownloadOrUpdateAsync(progress, _downloadQueueService.HasActiveGalleryDlJobs, ct)
                .ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            ApplyGalleryDlStatus(status, isError: false);
        }
        catch (OperationCanceledException)
        {
            // Superseded or disposed.
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.DownloadOrUpdateGalleryDlAsync", ex);
            if (!_disposed)
            {
                IsGalleryDlError = true;
                GalleryDlStatusMessage = ex.Message;
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsGalleryDlDownloading = false;
                IsGalleryDlBusy = false;
            }
        }
    }

    private bool CanRunGalleryDlAction() => !IsGalleryDlBusy;

    private void ApplyGalleryDlQuickStatus()
    {
        if (_disposed || IsGalleryDlBusy)
        {
            return;
        }

        GalleryDlToolStatus quick = _galleryDlToolManager.GetQuickInstalledStatus();
        if (GalleryDlState == GalleryDlInstallState.UpdateAvailable &&
            quick.State == GalleryDlInstallState.UpToDate &&
            !string.IsNullOrWhiteSpace(GalleryDlLatestVersionLabel))
        {
            return;
        }

        ApplyGalleryDlStatus(quick, isError: false);
    }

    private async Task RefreshGalleryDlInstalledStatusAsync()
    {
        if (_disposed || IsGalleryDlBusy)
        {
            return;
        }

        // Skip subprocess probe when quick check already confirmed missing or has a cached version.
        GalleryDlToolStatus quick = _galleryDlToolManager.GetQuickInstalledStatus();
        if (quick.State == GalleryDlInstallState.NotInstalled ||
            !string.IsNullOrWhiteSpace(quick.InstalledVersion))
        {
            if (!(GalleryDlState == GalleryDlInstallState.UpdateAvailable &&
                  quick.State == GalleryDlInstallState.UpToDate &&
                  !string.IsNullOrWhiteSpace(GalleryDlLatestVersionLabel)))
            {
                ApplyGalleryDlStatus(quick, isError: false);
            }

            return;
        }

        try
        {
            GalleryDlToolStatus status = await _galleryDlToolManager.GetInstalledStatusAsync().ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            if (GalleryDlState == GalleryDlInstallState.UpdateAvailable && status.State == GalleryDlInstallState.UpToDate && !string.IsNullOrWhiteSpace(GalleryDlLatestVersionLabel))
            {
                // Preserve already-known UpdateAvailable state until updated or rechecked.
                return;
            }

            ApplyGalleryDlStatus(status, isError: false);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.RefreshGalleryDlInstalledStatusAsync", ex);
        }
    }

    private void ApplyGalleryDlStatus(GalleryDlToolStatus status, bool isError)
    {
        GalleryDlState = status.State;
        GalleryDlVersionLabel = string.IsNullOrWhiteSpace(status.InstalledVersion)
            ? (status.State == GalleryDlInstallState.NotInstalled ? "Not installed" : "Installed")
            : $"v{status.InstalledVersion}";
        GalleryDlLatestVersionLabel = string.IsNullOrWhiteSpace(status.LatestVersion)
            ? string.Empty
            : $"Latest: v{status.LatestVersion}";
        GalleryDlStatusMessage = status.StatusMessage;
        IsGalleryDlError = isError;
    }

    private CancellationTokenSource ResetGalleryDlCts()
    {
        var next = new CancellationTokenSource();
        CancellationTokenSource? prev = Interlocked.Exchange(ref _galleryDlCts, next);
        prev?.Cancel();
        prev?.Dispose();
        return next;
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
        UpdateDownloadErrorText = string.Empty;
        PendingUpdateVersion = result.IsUpdateAvailable ? result.TargetVersion : null;
        PendingUpdateNotesMarkdown = result.IsUpdateAvailable ? result.ReleaseNotesMarkdown : null;
        HasPendingUpdate = result.IsUpdateAvailable;
        UpdateStatusText = result.StatusMessage;
        UpdateCheckTooltip = string.IsNullOrWhiteSpace(result.StatusMessage)
            ? "Check GitHub Releases for updates"
            : result.StatusMessage;
        if (result.IsUpdateAvailable)
        {
            CancelUpdatePhaseResetTimer();
            UpdateCheckPhase = UpdateCheckButtonPhase.Idle;
        }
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
        CancelUpdatePhaseResetTimer();
        IsCheckingUpdates = true;
        IsUpdateDownloaded = false;
        UpdateDownloadProgress = 0.0;
        UpdateDownloadPercentText = "0%";
        UpdateDownloadErrorText = string.Empty;
        UpdateStatusText = "Checking for updates...";
        UpdateCheckPhase = UpdateCheckButtonPhase.Checking;
        UpdateCheckTooltip = "Checking GitHub Releases for updates...";
        try
        {
            UpdateCheckResult result = await _updateService.CheckForUpdatesAsync().ConfigureAwait(true);
            PendingUpdateVersion = result.IsUpdateAvailable ? result.TargetVersion : null;
            PendingUpdateNotesMarkdown = result.IsUpdateAvailable ? result.ReleaseNotesMarkdown : null;
            HasPendingUpdate = result.IsUpdateAvailable;
            UpdateStatusText = result.StatusMessage;
            UpdateCheckTooltip = string.IsNullOrWhiteSpace(result.StatusMessage)
                ? "Check GitHub Releases for updates"
                : result.StatusMessage;

            if (result.IsUpdateAvailable)
            {
                UpdateCheckPhase = UpdateCheckButtonPhase.Idle;
            }
            else
            {
                UpdateCheckPhase = result.Outcome switch
                {
                    UpdateCheckOutcome.UpToDate => UpdateCheckButtonPhase.UpToDate,
                    UpdateCheckOutcome.DevBuild => UpdateCheckButtonPhase.DevBuild,
                    UpdateCheckOutcome.Failed => UpdateCheckButtonPhase.Failed,
                    _ => UpdateCheckButtonPhase.Idle
                };
                ScheduleUpdatePhaseReset();
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.CheckForUpdatesAsync", ex);
            string message = AppUpdateService.FormatUpdateError(ex);
            UpdateStatusText = message;
            UpdateCheckTooltip = message;
            UpdateCheckPhase = UpdateCheckButtonPhase.Failed;
            ScheduleUpdatePhaseReset();
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    private void ScheduleUpdatePhaseReset()
    {
        if (_disposed || UpdateCheckPhase is UpdateCheckButtonPhase.Idle or UpdateCheckButtonPhase.Checking)
        {
            return;
        }

        _scheduledUpdateResetGeneration = ++_updatePhaseResetGeneration;
        if (_updatePhaseResetTimer is null)
        {
            _updatePhaseResetTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(2800)
            };
            _updatePhaseResetTimer.Tick += (_, _) =>
            {
                _updatePhaseResetTimer?.Stop();
                if (_disposed || _scheduledUpdateResetGeneration != _updatePhaseResetGeneration || IsCheckingUpdates || HasPendingUpdate)
                {
                    return;
                }

                UpdateCheckPhase = UpdateCheckButtonPhase.Idle;
            };
        }
        else
        {
            _updatePhaseResetTimer.Stop();
        }

        _updatePhaseResetTimer.Start();
    }

    private void CancelUpdatePhaseResetTimer()
    {
        _updatePhaseResetGeneration++;
        _updatePhaseResetTimer?.Stop();
    }

    private bool CanCheckForUpdates() => !IsCheckingUpdates && !IsDownloadingUpdate;

    [RelayCommand(CanExecute = nameof(CanDownloadUpdate))]
    private async Task DownloadUpdateAsync()
    {
        IsDownloadingUpdate = true;
        IsUpdateDownloaded = false;
        UpdateDownloadProgress = 0.0;
        UpdateDownloadPercentText = "0%";
        UpdateDownloadErrorText = string.Empty;
        UpdateStatusText = "Downloading update...";
        try
        {
            await _updateService.DownloadUpdateAsync(
                percent => Dispatcher.UIThread.Post(() =>
                {
                    int clamped = Math.Clamp(percent, 0, 100);
                    UpdateDownloadProgress = clamped;
                    UpdateDownloadPercentText = string.Create(CultureInfo.InvariantCulture, $"{clamped}%");
                }))
                .ConfigureAwait(true);

            UpdateDownloadProgress = 100.0;
            UpdateDownloadPercentText = "100%";
            IsUpdateDownloaded = true;
            UpdateStatusText = "Applying update and restarting...";
            IsDownloadingUpdate = false;
            _updateService.ApplyDownloadedUpdateAndRestart();
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.DownloadUpdateAsync", ex);
            IsUpdateDownloaded = false;
            string errorMessage = AppUpdateService.FormatUpdateError(ex);
            UpdateDownloadErrorText = errorMessage;
            UpdateStatusText = errorMessage;
        }
        finally
        {
            IsDownloadingUpdate = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanInstallUpdate))]
    private void InstallUpdate()
    {
        try
        {
            _updateService.ApplyDownloadedUpdateAndRestart();
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.InstallUpdate", ex);
            UpdateStatusText = AppUpdateService.FormatUpdateError(ex);
        }
    }

    [RelayCommand]
    private void RequestResetSettings()
    {
        OpenConfirmation(
            title: "Reset Settings",
            message: "Reset appearance, library, reader, and downloader preferences to defaults? Your library folders, downloaded files, and reading progress will not be affected.",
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
                _downloadQueueService.NotifySettingsChanged();
                RefreshFileAssociationStatus();
                return Task.CompletedTask;
            });
    }

    partial void OnIsFileAssociationsRegisteredChanged(bool value)
    {
        if (_isSyncingFileAssociations)
        {
            return;
        }

        FileAssociationResult result;
        if (value)
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
            {
                FileAssociationStatus current = _fileAssociationService.GetStatus();
                _isSyncingFileAssociations = true;
                IsFileAssociationsRegistered = current.IsRegistered;
                _isSyncingFileAssociations = false;
                FileAssociationStatusText = current.Summary;
                FileAssociationFeedbackText = "Could not locate Miharu.exe to register file associations.";
                IsFileAssociationFeedbackError = true;
                IsFileAssociationFeedbackVisible = true;
                return;
            }

            result = _fileAssociationService.RegisterCurrentUserAssociations(exePath);
        }
        else
        {
            result = _fileAssociationService.UnregisterCurrentUserAssociations();
        }

        _isSyncingFileAssociations = true;
        IsFileAssociationsRegistered = result.Status.IsRegistered;
        _isSyncingFileAssociations = false;
        FileAssociationStatusText = result.Status.Summary;
        FileAssociationFeedbackText = result.Succeeded ? string.Empty : result.Message;
        IsFileAssociationFeedbackError = !result.Succeeded;
        IsFileAssociationFeedbackVisible = !result.Succeeded && !string.IsNullOrWhiteSpace(result.Message);
    }

    private void RefreshFileAssociationStatus()
    {
        FileAssociationStatus status = _fileAssociationService.GetStatus();
        _isSyncingFileAssociations = true;
        IsFileAssociationsRegistered = status.IsRegistered;
        _isSyncingFileAssociations = false;
        FileAssociationStatusText = status.Summary;

        // Surface path-mismatch note inline without mutating registry state.
        bool hasPathMismatch = status.IsSupportedOnPlatform &&
                               !status.IsRegistered &&
                               !string.IsNullOrWhiteSpace(status.RegisteredExecutablePath);
        if (hasPathMismatch)
        {
            FileAssociationFeedbackText = status.Summary;
            IsFileAssociationFeedbackError = false;
            IsFileAssociationFeedbackVisible = true;
        }
        else if (!IsFileAssociationFeedbackError)
        {
            FileAssociationFeedbackText = string.Empty;
            IsFileAssociationFeedbackVisible = false;
        }
    }

    [RelayCommand]
    private void OpenWindowsDefaultApps()
    {
        FileAssociationResult result = _fileAssociationService.OpenDefaultAppsSettings();
        FileAssociationStatusText = result.Status.Summary;
        FileAssociationFeedbackText = result.Succeeded ? string.Empty : result.Message;
        IsFileAssociationFeedbackError = !result.Succeeded;
        IsFileAssociationFeedbackVisible = !result.Succeeded && !string.IsNullOrWhiteSpace(result.Message);
    }

    [RelayCommand]
    private void OpenGitHubRepo() => OpenExternalUrl(AppUpdateService.RepositoryUrl);

    [RelayCommand]
    private void OpenReleaseNotes()
    {
        IsLicensesDialogOpen = false;
        CloseConfirmation();
        _releaseNotesFetchGeneration++;
        IsLoadingReleaseNotes = false;

        ReleaseNotesDialogTitle = "Release Notes";
        ReleaseNotesDialogSubtitle = "Current and previous release";
        _activeReleaseNotesGitHubUrl = $"{AppUpdateService.RepositoryUrl}/releases";

        DisplayedChangelogReleases.Clear();
        ReleaseNotesFallbackMessage = string.Empty;

        string? markdown = LoadEmbeddedChangelogMarkdown();
        IReadOnlyList<ChangelogRelease> parsed = ChangelogParser.ParseDocument(markdown);
        IReadOnlyList<ChangelogRelease> selected = ChangelogParser.SelectCurrentAndPrevious(parsed, AppVersionLabel);
        foreach (ChangelogRelease release in selected)
        {
            DisplayedChangelogReleases.Add(release);
        }

        if (DisplayedChangelogReleases.Count == 0)
        {
            ReleaseNotesFallbackMessage = "Local release notes are unavailable in this build. You can view the full changelog on GitHub.";
        }

        OnPropertyChanged(nameof(HasDisplayedChangelogReleases));
        OnPropertyChanged(nameof(ShowReleaseNotesFallback));
        IsReleaseNotesDialogOpen = true;
    }

    [RelayCommand]
    private async Task ViewPendingUpdateChangelogAsync()
    {
        IsLicensesDialogOpen = false;
        CloseConfirmation();

        int generation = ++_releaseNotesFetchGeneration;
        string? targetVersion = PendingUpdateVersion;
        string displayVersion = string.IsNullOrWhiteSpace(targetVersion)
            ? "Update"
            : $"v{ChangelogParser.NormalizeVersion(targetVersion)}";

        ReleaseNotesDialogTitle = string.IsNullOrWhiteSpace(targetVersion)
            ? "Update Release Notes"
            : $"What's New in {displayVersion}";
        ReleaseNotesDialogSubtitle = "Incoming update";
        _activeReleaseNotesGitHubUrl = AppUpdateService.TryValidateSemVerTag(targetVersion, out string cleanVersion)
            ? $"{AppUpdateService.RepositoryUrl}/releases/tag/v{cleanVersion}"
            : $"{AppUpdateService.RepositoryUrl}/releases";

        DisplayedChangelogReleases.Clear();
        ReleaseNotesFallbackMessage = string.Empty;
        OnPropertyChanged(nameof(HasDisplayedChangelogReleases));
        OnPropertyChanged(nameof(ShowReleaseNotesFallback));
        IsReleaseNotesDialogOpen = true;

        string? markdown = PendingUpdateNotesMarkdown;
        if (string.IsNullOrWhiteSpace(markdown) && !string.IsNullOrWhiteSpace(targetVersion))
        {
            IsLoadingReleaseNotes = true;
            try
            {
                markdown = await _updateService.FetchReleaseNotesMarkdownAsync(targetVersion).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                CrashLogger.LogException("SettingsViewModel.ViewPendingUpdateChangelogAsync", ex);
                markdown = null;
            }
            finally
            {
                if (!_disposed && generation == _releaseNotesFetchGeneration)
                {
                    IsLoadingReleaseNotes = false;
                }
            }

            if (_disposed || generation != _releaseNotesFetchGeneration)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(markdown))
            {
                PendingUpdateNotesMarkdown = markdown;
            }
        }
        else
        {
            IsLoadingReleaseNotes = false;
        }

        ChangelogRelease? parsed = ChangelogParser.ParseSingleRelease(displayVersion, releaseDate: null, markdown);
        if (parsed is not null)
        {
            DisplayedChangelogReleases.Add(parsed);
        }
        else
        {
            ReleaseNotesFallbackMessage = "Release notes aren't available offline right now. You can view the full changelog on GitHub.";
        }

        OnPropertyChanged(nameof(HasDisplayedChangelogReleases));
        OnPropertyChanged(nameof(ShowReleaseNotesFallback));
    }

    [RelayCommand]
    private void CloseReleaseNotesDialog()
    {
        _releaseNotesFetchGeneration++;
        IsLoadingReleaseNotes = false;
        IsReleaseNotesDialogOpen = false;
    }

    [RelayCommand]
    private void OpenFullChangelogOnGitHub() => OpenExternalUrl(_activeReleaseNotesGitHubUrl);

    [RelayCommand]
    private void OpenLicensesDialog()
    {
        CloseReleaseNotesDialog();
        CloseConfirmation();
        IsLicensesDialogOpen = true;
    }

    [RelayCommand]
    private void CloseLicensesDialog() => IsLicensesDialogOpen = false;

    internal static string? LoadEmbeddedChangelogMarkdown()
    {
        const string resourceName = "Miharu.Desktop.Assets.CHANGELOG.md";
        Assembly assembly = typeof(SettingsViewModel).Assembly;
        using Stream? stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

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
