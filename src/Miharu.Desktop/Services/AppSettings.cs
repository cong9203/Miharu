using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;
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
    public bool AutoWatchLibraryFolders { get; init; } = true;
    public bool SyncMetadataToComicInfoXml { get; init; }
    public LibrarySortOption DefaultSort { get; init; } = LibrarySortOption.TitleAscending;
    public BrowseViewMode BrowseViewMode { get; init; } = BrowseViewMode.Large;

    // Reader Preferences
    public ReadingMode DefaultReadingMode { get; init; } = ReadingMode.SinglePage;
    public ReadingDirection DefaultReadingDirection { get; init; } = ReadingDirection.RightToLeft;
    public bool DefaultOffsetFirstPage { get; init; } = true;
    public FitMode DefaultFitMode { get; init; } = FitMode.FitHeight;
    public ReaderBackgroundTone DefaultReaderBackground { get; init; } = ReaderBackgroundTone.Dark;
    public ChapterTransitionMode DefaultChapterTransition { get; init; } = ChapterTransitionMode.Interstitial;
    public PageTransitionMode DefaultPageTransition { get; init; } = PageTransitionMode.Default;
    public bool IsHudAutoHideEnabled { get; init; } = true;
    public bool DefaultAutoCropWhiteMargins { get; init; }
    public bool StartReadingInFullscreen { get; init; }

    // Storage & Cache
    public int ReaderRamCacheLimitMb { get; init; } = 256;

    // Updates
    public bool AutoCheckUpdatesOnStartup { get; init; } = true;

    // Online Sources — Sidebar Visibility
    public bool ShowPixivInSidebar { get; init; } = true;
    public bool ShowMangaDexInSidebar { get; init; } = true;

    // Online Sources — Pixiv
    public string PixivRefreshToken { get; init; } = string.Empty;
    public PixivReadingQuality PixivReadingQuality { get; init; } = PixivReadingQuality.Good;
    public int PixivPreloadNextPages { get; init; } = 2;

    // Online Sources — MangaDex
    public string[] MangaDexChapterLanguages { get; init; } = [.. MangaDexLanguage.DefaultCodes];
    public string[] MangaDexContentRatings { get; init; } = [.. MangaDexContentRating.DefaultRatings];
    public MangaDexReadingQuality MangaDexReadingQuality { get; init; } = MangaDexReadingQuality.Original;
    public int MangaDexPreloadNextPages { get; init; } = 2;
    public bool MangaDexAutoDownloadUpdates { get; init; } = true;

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

        FitMode fitMode = Enum.IsDefined(DefaultFitMode)
            ? DefaultFitMode
            : FitMode.FitHeight;

        PageTransitionMode pageTransition = Enum.IsDefined(DefaultPageTransition)
            ? DefaultPageTransition
            : PageTransitionMode.Default;

        int ramLimitMb = SupportedRamCacheLimitsMb.Contains(ReaderRamCacheLimitMb)
            ? ReaderRamCacheLimitMb
            : 256;

        PixivReadingQuality pixivQuality = Enum.IsDefined(PixivReadingQuality)
            ? PixivReadingQuality
            : PixivReadingQuality.Good;

        int pixivPreload = PixivPreloadWindowCalculator.ClampPreloadCount(PixivPreloadNextPages);
        string pixivToken = PixivRefreshToken?.Trim() ?? string.Empty;

        string[] mangaDexLangs = MangaDexLanguage.SanitizeCodes(MangaDexChapterLanguages, allowEmptyForAll: true);
        string[] mangaDexRatings = MangaDexContentRating.SanitizeRatings(MangaDexContentRatings);
        MangaDexReadingQuality mangaDexQuality = Enum.IsDefined(MangaDexReadingQuality)
            ? MangaDexReadingQuality
            : MangaDexReadingQuality.Original;
        int mangaDexPreload = MangaDexPreloadHelper.ClampPreloadCount(MangaDexPreloadNextPages);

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
            DefaultPageTransition = pageTransition,
            ReaderRamCacheLimitMb = ramLimitMb,
            PixivRefreshToken = pixivToken,
            PixivReadingQuality = pixivQuality,
            PixivPreloadNextPages = pixivPreload,
            MangaDexChapterLanguages = mangaDexLangs,
            MangaDexContentRatings = mangaDexRatings,
            MangaDexReadingQuality = mangaDexQuality,
            MangaDexPreloadNextPages = mangaDexPreload,
            DownloadDirectory = downloadDir,
            DownloadFileNamingFormat = namingFormat,
            DownloadMaxConcurrent = maxConcurrent,
            PixivDownloadRule = pixivRule,
            MangaDexDownloadRule = mangaDexRule,
            HitomiDownloadRule = hitomiRule,
            OtherDownloadRule = otherRule
        };
    }

    public bool Equals(AppSettings? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return ThemeMode == other.ThemeMode
            && string.Equals(AccentHex, other.AccentHex, StringComparison.Ordinal)
            && IsAdaptiveCoverTintEnabled == other.IsAdaptiveCoverTintEnabled
            && IsGlassTransparencyEnabled == other.IsGlassTransparencyEnabled
            && IsAmbientTintEnabled == other.IsAmbientTintEnabled
            && StartMaximized == other.StartMaximized
            && StartDirectlyInLastReading == other.StartDirectlyInLastReading
            && StartInLastReadingLibraryOnly == other.StartInLastReadingLibraryOnly
            && AutoScanOnStartup == other.AutoScanOnStartup
            && AutoWatchLibraryFolders == other.AutoWatchLibraryFolders
            && SyncMetadataToComicInfoXml == other.SyncMetadataToComicInfoXml
            && DefaultSort == other.DefaultSort
            && BrowseViewMode == other.BrowseViewMode
            && DefaultReadingMode == other.DefaultReadingMode
            && DefaultReadingDirection == other.DefaultReadingDirection
            && DefaultOffsetFirstPage == other.DefaultOffsetFirstPage
            && DefaultFitMode == other.DefaultFitMode
            && DefaultReaderBackground == other.DefaultReaderBackground
            && DefaultChapterTransition == other.DefaultChapterTransition
            && DefaultPageTransition == other.DefaultPageTransition
            && IsHudAutoHideEnabled == other.IsHudAutoHideEnabled
            && DefaultAutoCropWhiteMargins == other.DefaultAutoCropWhiteMargins
            && StartReadingInFullscreen == other.StartReadingInFullscreen
            && ReaderRamCacheLimitMb == other.ReaderRamCacheLimitMb
            && AutoCheckUpdatesOnStartup == other.AutoCheckUpdatesOnStartup
            && ShowPixivInSidebar == other.ShowPixivInSidebar
            && ShowMangaDexInSidebar == other.ShowMangaDexInSidebar
            && string.Equals(PixivRefreshToken, other.PixivRefreshToken, StringComparison.Ordinal)
            && PixivReadingQuality == other.PixivReadingQuality
            && PixivPreloadNextPages == other.PixivPreloadNextPages
            && MangaDexChapterLanguages.SequenceEqual(other.MangaDexChapterLanguages, StringComparer.OrdinalIgnoreCase)
            && MangaDexContentRatings.SequenceEqual(other.MangaDexContentRatings, StringComparer.OrdinalIgnoreCase)
            && MangaDexReadingQuality == other.MangaDexReadingQuality
            && MangaDexPreloadNextPages == other.MangaDexPreloadNextPages
            && MangaDexAutoDownloadUpdates == other.MangaDexAutoDownloadUpdates
            && string.Equals(DownloadDirectory, other.DownloadDirectory, StringComparison.Ordinal)
            && DownloadFileNamingFormat == other.DownloadFileNamingFormat
            && DownloadGenerateComicInfoXml == other.DownloadGenerateComicInfoXml
            && DownloadMaxConcurrent == other.DownloadMaxConcurrent
            && Equals(PixivDownloadRule, other.PixivDownloadRule)
            && Equals(MangaDexDownloadRule, other.MangaDexDownloadRule)
            && Equals(HitomiDownloadRule, other.HitomiDownloadRule)
            && Equals(OtherDownloadRule, other.OtherDownloadRule);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ThemeMode);
        hash.Add(AccentHex);
        hash.Add(DefaultPageTransition);
        hash.Add(AutoWatchLibraryFolders);
        hash.Add(SyncMetadataToComicInfoXml);
        hash.Add(ShowPixivInSidebar);
        hash.Add(ShowMangaDexInSidebar);
        hash.Add(PixivRefreshToken);
        hash.Add(MangaDexReadingQuality);
        hash.Add(MangaDexPreloadNextPages);
        hash.Add(MangaDexAutoDownloadUpdates);
        hash.Add(DownloadDirectory);
        hash.Add(DownloadMaxConcurrent);
        return hash.ToHashCode();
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
