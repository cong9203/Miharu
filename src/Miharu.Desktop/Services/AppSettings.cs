using Miharu.Core.Models;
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
    public static readonly int[] SupportedRamCacheLimitsMb = [128, 256, 512];

    // General / Appearance
    public ThemePreference ThemeMode { get; init; } = ThemePreference.System;
    public string AccentHex { get; init; } = AdaptiveColorCalculator.DefaultAccentHex;
    public bool IsAdaptiveCoverTintEnabled { get; init; } = true;
    public bool IsGlassTransparencyEnabled { get; init; } = true;
    public bool IsAmbientTintEnabled { get; init; } = true;

    // Library
    public bool AutoScanOnStartup { get; init; } = true;
    public LibrarySortOption DefaultSort { get; init; } = LibrarySortOption.TitleAscending;

    // Reader Preferences
    public ReadingMode DefaultReadingMode { get; init; } = ReadingMode.SinglePage;
    public ReadingDirection DefaultReadingDirection { get; init; } = ReadingDirection.RightToLeft;
    public bool DefaultOffsetFirstPage { get; init; } = true;
    public FitMode DefaultFitMode { get; init; } = FitMode.FitHeight;
    public ReaderBackgroundTone DefaultReaderBackground { get; init; } = ReaderBackgroundTone.Dark;
    public ChapterTransitionMode DefaultChapterTransition { get; init; } = ChapterTransitionMode.Interstitial;
    public bool IsHudAutoHideEnabled { get; init; } = true;

    // Storage & Cache
    public int ReaderRamCacheLimitMb { get; init; } = 256;

    // Updates
    public bool AutoCheckUpdatesOnStartup { get; init; } = true;

    /// <summary>
    /// Creates a fresh default <see cref="AppSettings"/> instance.
    /// </summary>
    public static AppSettings CreateDefault() => new();

    /// <summary>
    /// Clamps and validates deserialized settings values so corrupt or out-of-range JSON values
    /// never leave the application in an invalid state.
    /// </summary>
    public AppSettings Sanitize()
    {
        string normalizedAccent = AdaptiveColorCalculator.TryParseHex(AccentHex, out RgbColor parsed)
            ? parsed.ToHex()
            : AdaptiveColorCalculator.DefaultAccentHex;

        ReadingDirection direction = DefaultReadingDirection == ReadingDirection.TopToBottom
            ? ReadingDirection.RightToLeft
            : DefaultReadingDirection;

        FitMode fitMode = DefaultFitMode is FitMode.FitHeight or FitMode.FitWidth or FitMode.FitPage
            ? DefaultFitMode
            : FitMode.FitHeight;

        int ramLimitMb = SupportedRamCacheLimitsMb.Contains(ReaderRamCacheLimitMb)
            ? ReaderRamCacheLimitMb
            : 256;

        return this with
        {
            AccentHex = normalizedAccent,
            DefaultReadingDirection = direction,
            DefaultFitMode = fitMode,
            ReaderRamCacheLimitMb = ramLimitMb
        };
    }
}
