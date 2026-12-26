namespace Miharu.Infrastructure.Imaging;

/// <summary>
/// Configurable dimensions, WebP encoding quality, and adaptive dominant color defaults.
/// </summary>
public sealed record CoverPipelineOptions
{
    /// <summary>
    /// Gets the default cover pipeline settings.
    /// </summary>
    public static CoverPipelineOptions Default { get; } = new();

    /// <summary>
    /// Maximum thumbnail width in pixels (default: 400).
    /// </summary>
    public int MaxWidth { get; init; } = 400;

    /// <summary>
    /// Maximum thumbnail height in pixels (default: 600).
    /// </summary>
    public int MaxHeight { get; init; } = 600;

    /// <summary>
    /// Lossy WebP encoding quality in range 1..100 (default: 82).
    /// </summary>
    public int WebpQuality { get; init; } = 82;

    /// <summary>
    /// Maximum sample dimension in pixels used when extracting the dominant color (default: 48).
    /// </summary>
    public int ColorSampleSize { get; init; } = 48;

    /// <summary>
    /// Uppercase <c>#RRGGBB</c> fallback returned for purely monochrome or grayscale covers.
    /// </summary>
    public string NeutralFallbackHex { get; init; } = "#64748B";
}
