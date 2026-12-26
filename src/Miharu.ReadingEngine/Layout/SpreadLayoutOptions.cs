namespace Miharu.ReadingEngine.Layout;

/// <summary>
/// Configuration options governing spread calculation in double-page layout mode.
/// </summary>
public sealed record SpreadLayoutOptions
{
    /// <summary>
    /// Default aspect ratio (width / height) above which a page is treated as a wide spread.
    /// </summary>
    public const double DefaultWidePageAspectRatioThreshold = 1.05;

    /// <summary>
    /// Gets the default spread layout options instance.
    /// </summary>
    public static SpreadLayoutOptions Default { get; } = new();

    /// <summary>
    /// Gets a value indicating whether page 0 is displayed alone as a cover in double-page mode.
    /// </summary>
    public bool OffsetFirstPage { get; init; } = true;

    /// <summary>
    /// Gets the width-to-height aspect ratio threshold above which a page is rendered solo as a wide spread.
    /// </summary>
    public double WidePageAspectRatioThreshold { get; init; } = DefaultWidePageAspectRatioThreshold;

    internal void Validate()
    {
        if (!double.IsFinite(WidePageAspectRatioThreshold) || WidePageAspectRatioThreshold <= 0d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(WidePageAspectRatioThreshold),
                WidePageAspectRatioThreshold,
                "Wide page aspect ratio threshold must be a finite positive number.");
        }
    }
}
