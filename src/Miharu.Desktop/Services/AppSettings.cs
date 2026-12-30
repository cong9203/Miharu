using Miharu.Core.Downloads;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Core.Theming;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Reader;
using Miharu.Desktop.ViewModels;
using Miharu.ReadingEngine.Layout;
using Miharu.ReadingEngine.Session;

namespace Miharu.Desktop.Services;

/// <summary>
/// Persisted application preferences stored as JSON alongside <c>miharu.db</c>.
/// </summary>
public sealed record AppSettings
{
    public static readonly int[] SupportedRamCacheLimitsMb = [128, 256, 512, 1024];
    public static readonly int[] SupportedConcurrentDownloadCounts = [1, 2, 3, 4, 5, 6, 7, 8];

    // General / Appearance
    public ThemePreference ThemeMode { get; init; } = ThemePreference.System;
    public string AccentHex { get; init; } = AdaptiveColorCalculator.DefaultAccentHex;
    public bool IsAdaptiveCoverTintEnabled { get; init; } = true;
    public bool IsGlassTransparencyEnabled { get; init; } = true;
    public bool IsAmbientTintEnabled { get; init; } = true;

    // General / App Behavior
    public bool StartMaximized { get; init; }
    public bool StartDirectlyInLastReading { get; init; }
    public bool StartInLastReadingLibraryOnly { get; init; }

    // Library
    public bool AutoScanOnStartup { get; init; } = true;
    public LibrarySortOption DefaultSort { get; init; } = LibrarySortOption.TitleAscending;
    public BrowseViewMode BrowseViewMode { get; init; } = BrowseViewMode.Large;

    // Reader Preferences
    public ReadingMode DefaultReadingMode { get; init; } = ReadingMode.SinglePage;
    public ReadingDirection DefaultReadingDirection { get; init; } = ReadingDirection.RightToLeft;
    public bool DefaultOffsetFirstPage { get; init; } = true;
    public FitMode DefaultFitMode { get; init; } = FitMode.FitHeight;
    public ReaderBackgroundTone DefaultReaderBackground { get; init; } = ReaderBackgroundTone.Dark;
    public ChapterTransitionMode DefaultChapterTransition { get; init; } = ChapterTransitionMode.Interstitial;
    public bool IsHudAutoHideEnabled { get; init; } = true;
    public bool DefaultAutoCropWhiteMargins { get; init; }
    public bool StartReadingInFullscreen { get; init; }

    // Storage & Cache
    public int ReaderRamCacheLimitMb { get; init; } = 256;

    // Updates
    public bool AutoCheckUpdatesOnStartup { get; init; } = true;

    // Pixiv — Online
    public string PixivRefreshToken { get; init; } = string.Empty;
    public PixivReadingQuality PixivReadingQuality { get; init; } = PixivReadingQuality.Good;
    public int PixivPreloadNextPages { get; init; } = 2;

    // Downloader — General & Per-Source Rules
    public string DownloadDirectory { get; init; } = GetDefaultDownloadDirectory();
    public DownloadFileNamingFormat DownloadFileNamingFormat { get; init; } = DownloadFileNamingFormat.Number;
    public bool DownloadGenerateComicInfoXml { get; init; } = true;
    public int DownloadMaxConcurrent { get; init; } = 2;
    public DownloadSourceRule PixivDownloadRule { get; init; } = DownloadPathTemplateResolver.GetDefaultRule(DownloadSourceKind.Pixiv);
    public DownloadSourceRule MangaDexDownloadRule { get; init; } = DownloadPathTemplateResolver.GetDefaultRule(DownloadSourceKind.MangaDex);
    public DownloadSourceRule HitomiDownloadRule { get; init; } = DownloadPathTemplateResolver.GetDefaultRule(DownloadSourceKind.Hitomi);
    public DownloadSourceRule OtherDownloadRule { get; init; } = DownloadPathTemplateResolver.GetDefaultRule(DownloadSourceKind.GalleryDl);

    /// <summary>
    /// Creates a fresh default <see cref="AppSettings"/> instance.
    /// </summary>
    public static AppSettings CreateDefault() => new();

    /// <summary>
    /// Resolves the default download destination (<c>%UserProfile%\Downloads\Miharu</c>,
    /// falling back to <c>%MyDocuments%\Miharu Downloads</c>).
    /// </summary>
    public static string GetDefaultDownloadDirectory()
    {
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            return Path.Combine(userProfile, "Downloads", "Miharu");
        }

        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrWhiteSpace(documents))
        {
            return Path.Combine(documents, "Miharu Downloads");
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Miharu", "Downloads");
    }

    public DownloadRuntimeSettings ToDownloadRuntimeSettings() => new(
        BaseDownloadDirectory: string.IsNullOrWhiteSpace(DownloadDirectory)
            ? GetDefaultDownloadDirectory()
            : DownloadDirectory,
        FileNamingFormat: DownloadFileNamingFormat,
        GenerateComicInfoXml: DownloadGenerateComicInfoXml,
        MaxConcurrentDownloads: DownloadMaxConcurrent,
        PixivRule: PixivDownloadRule,
        MangaDexRule: MangaDexDownloadRule,
        HitomiRule: HitomiDownloadRule,
        OtherRule: OtherDownloadRule);

    /// <summary>
    /// Clamps and validates deserialized settings values so corrupt or out-of-range JSON values
    /// never leave the application in an invalid state.
    /// </summary>
    public AppSettings Sanitize()
    {
        string normalizedAccent = ThemeService.NormalizeGlobalAccentHex(AccentHex);

        ReadingDirection direction = DefaultReadingDirection == ReadingDirection.TopToBottom
            ? ReadingDirection.RightToLeft
            : DefaultReadingDirection;

        FitMode fitMode = DefaultFitMode is FitMode.FitHeight or FitMode.FitWidth or FitMode.FitPage
            ? DefaultFitMode
            : FitMode.FitHeight;

        int ramLimitMb = SupportedRamCacheLimitsMb.Contains(ReaderRamCacheLimitMb)
            ? ReaderRamCacheLimitMb
            : 256;

        PixivReadingQuality pixivQuality = Enum.IsDefined(PixivReadingQuality)
            ? PixivReadingQuality
            : PixivReadingQuality.Good;

        int pixivPreload = PixivPreloadWindowCalculator.ClampPreloadCount(PixivPreloadNextPages);
        string pixivToken = PixivRefreshToken?.Trim() ?? string.Empty;
        BrowseViewMode viewMode = Enum.IsDefined(BrowseViewMode)
            ? BrowseViewMode
            : BrowseViewMode.Large;

        string downloadDir = string.IsNullOrWhiteSpace(DownloadDirectory)
            ? GetDefaultDownloadDirectory()
            : DownloadDirectory.Trim();

        DownloadFileNamingFormat namingFormat = Enum.IsDefined(DownloadFileNamingFormat)
            ? DownloadFileNamingFormat
            : DownloadFileNamingFormat.Number;

        int maxConcurrent = Math.Clamp(DownloadMaxConcurrent, 1, 8);

        DownloadSourceRule pixivRule = SanitizeRule(PixivDownloadRule, DownloadSourceKind.Pixiv);
        DownloadSourceRule mangaDexRule = SanitizeRule(MangaDexDownloadRule, DownloadSourceKind.MangaDex);
        DownloadSourceRule hitomiRule = SanitizeRule(HitomiDownloadRule, DownloadSourceKind.Hitomi);
        DownloadSourceRule otherRule = SanitizeRule(OtherDownloadRule, DownloadSourceKind.GalleryDl);

        return this with
        {
            AccentHex = normalizedAccent,
            BrowseViewMode = viewMode,
            DefaultReadingDirection = direction,
            DefaultFitMode = fitMode,
            ReaderRamCacheLimitMb = ramLimitMb,
            PixivRefreshToken = pixivToken,
            PixivReadingQuality = pixivQuality,
            PixivPreloadNextPages = pixivPreload,
            DownloadDirectory = downloadDir,
            DownloadFileNamingFormat = namingFormat,
            DownloadMaxConcurrent = maxConcurrent,
            PixivDownloadRule = pixivRule,
            MangaDexDownloadRule = mangaDexRule,
            HitomiDownloadRule = hitomiRule,
            OtherDownloadRule = otherRule
        };
    }

    private static DownloadSourceRule SanitizeRule(DownloadSourceRule? rule, DownloadSourceKind kind)
    {
        DownloadSourceRule fallback = DownloadPathTemplateResolver.GetDefaultRule(kind);
        if (rule is null)
        {
            return fallback;
        }

        DownloadOutputFormat format = Enum.IsDefined(rule.OutputFormat)
            ? rule.OutputFormat
            : fallback.OutputFormat;

        string pattern = string.IsNullOrWhiteSpace(rule.SubfolderPattern)
            ? fallback.SubfolderPattern
            : rule.SubfolderPattern.Trim();

        return new DownloadSourceRule(format, pattern);
    }
}
