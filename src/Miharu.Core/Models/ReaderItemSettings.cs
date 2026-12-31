namespace Miharu.Core.Models;

/// <summary>
/// Identifies the ownership scope of persisted per-item Reader settings.
/// Local Library series, saved Pixiv artworks, and saved MangaDex titles persist
/// per-item overrides; unsaved online items fall back to global settings.
/// </summary>
public enum ReaderItemSourceKind
{
    LocalSeries = 0,
    PixivSavedArtwork = 1,
    MangaDexSavedManga = 2
}

/// <summary>
/// Identifies the origin of the most recently opened item for startup resumption.
/// </summary>
public enum LastReadSourceType
{
    Library = 0,
    Pixiv = 1,
    MangaDex = 2
}

/// <summary>
/// Pure domain representation of the Reader's page fit preference.
/// Matches <c>Miharu.ReadingEngine.Layout.FitMode</c> integer values cleanly across layers.
/// </summary>
public enum ReaderFitPreference
{
    FitHeight = 0,
    FitWidth = 1,
    FitPage = 2,
    Original = 3
}

/// <summary>
/// Immutable color-adjustment parameters applied in real time on the GPU inside the Reader.
/// </summary>
public sealed record ReaderColorFilterSettings(
    bool IsGrayscale = false,
    double Brightness = 0.0,
    double Saturation = 0.0,
    double Contrast = 0.0,
    double Sepia = 0.0,
    double Hue = 0.0)
{
    public const double MinBrightness = -50.0;
    public const double MaxBrightness = 50.0;
    public const double MinSaturation = -100.0;
    public const double MaxSaturation = 100.0;
    public const double MinContrast = -50.0;
    public const double MaxContrast = 100.0;
    public const double MinSepia = 0.0;
    public const double MaxSepia = 100.0;
    public const double MinHue = -180.0;
    public const double MaxHue = 180.0;

    public static ReaderColorFilterSettings Default { get; } = new();

    /// <summary>
    /// Returns <see langword="true"/> when all color adjustments are at their neutral identity values.
    /// </summary>
    public bool IsIdentity =>
        !IsGrayscale &&
        Math.Abs(Brightness) < 0.001 &&
        Math.Abs(Saturation) < 0.001 &&
        Math.Abs(Contrast) < 0.001 &&
        Math.Abs(Sepia) < 0.001 &&
        Math.Abs(Hue) < 0.001;

    /// <summary>
    /// Clamps all slider values to their valid finite bounds.
    /// </summary>
    public ReaderColorFilterSettings Sanitize() => new(
        IsGrayscale: IsGrayscale,
        Brightness: ClampFinite(Brightness, MinBrightness, MaxBrightness),
        Saturation: ClampFinite(Saturation, MinSaturation, MaxSaturation),
        Contrast: ClampFinite(Contrast, MinContrast, MaxContrast),
        Sepia: ClampFinite(Sepia, MinSepia, MaxSepia),
        Hue: ClampFinite(Hue, MinHue, MaxHue));

    private static double ClampFinite(double value, double min, double max) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : 0.0;
}

/// <summary>
/// Per-item persisted Reader overrides stored in SQLite for Local Library series and Saved Pixiv artworks.
/// </summary>
public sealed record ReaderItemSettings(
    ReaderItemSourceKind SourceKind,
    string ItemKey,
    ReadingMode ReadingMode,
    ReadingDirection ReadingDirection,
    ReaderFitPreference FitMode,
    bool OffsetFirstPage,
    bool AutoCropWhiteMargins,
    ReaderColorFilterSettings ColorFilter,
    DateTimeOffset UpdatedAtUtc,
    PageTransitionMode PageTransition = PageTransitionMode.Default)
{
    public ReaderItemSettings Sanitize()
    {
        ReadingMode mode = Enum.IsDefined(ReadingMode) ? ReadingMode : ReadingMode.SinglePage;
        ReadingDirection direction = Enum.IsDefined(ReadingDirection) && ReadingDirection != ReadingDirection.TopToBottom
            ? ReadingDirection
            : ReadingDirection.RightToLeft;
        ReaderFitPreference fit = Enum.IsDefined(FitMode)
            ? FitMode
            : ReaderFitPreference.FitHeight;
        PageTransitionMode transition = Enum.IsDefined(PageTransition)
            ? PageTransition
            : PageTransitionMode.Default;

        return this with
        {
            ItemKey = ItemKey?.Trim() ?? string.Empty,
            ReadingMode = mode,
            ReadingDirection = direction,
            FitMode = fit,
            PageTransition = transition,
            ColorFilter = (ColorFilter ?? ReaderColorFilterSettings.Default).Sanitize()
        };
    }
}

/// <summary>
/// Tracks the single most recently opened item (Library or Pixiv) for optional direct resumption on startup.
/// </summary>
public sealed record LastReadState(
    LastReadSourceType SourceType,
    string ItemKey,
    string? ChapterKey,
    int PageIndex,
    DateTimeOffset UpdatedAtUtc);
