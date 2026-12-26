using Miharu.Core.Models;
using Miharu.ReadingEngine.Layout;

namespace Miharu.ReadingEngine.Session;

/// <summary>
/// Initial configuration options for a <see cref="ReadingSession"/>.
/// </summary>
public sealed record ReadingSessionOptions
{
    /// <summary>
    /// Gets the default reading session options instance.
    /// </summary>
    public static ReadingSessionOptions Default { get; } = new();

    /// <summary>
    /// Gets the initial page layout mode.
    /// </summary>
    public ReadingMode ReadingMode { get; init; } = ReadingMode.SinglePage;

    /// <summary>
    /// Gets the initial reading direction.
    /// </summary>
    public ReadingDirection ReadingDirection { get; init; } = ReadingDirection.RightToLeft;

    /// <summary>
    /// Gets the initial viewport fit mode.
    /// </summary>
    public FitMode FitMode { get; init; } = FitMode.FitPage;

    /// <summary>
    /// Gets the initial zoom multiplier.
    /// </summary>
    public double ZoomFactor { get; init; } = 1.0;

    /// <summary>
    /// Gets the minimum allowed zoom multiplier.
    /// </summary>
    public double MinZoomFactor { get; init; } = 0.25;

    /// <summary>
    /// Gets the maximum allowed zoom multiplier.
    /// </summary>
    public double MaxZoomFactor { get; init; } = 5.0;

    /// <summary>
    /// Gets a value indicating whether page 0 is treated as a solo cover in double-page mode.
    /// </summary>
    public bool OffsetFirstPage { get; init; } = true;

    /// <summary>
    /// Gets the width-to-height aspect ratio threshold above which a page is treated as a wide spread.
    /// </summary>
    public double WidePageAspectRatioThreshold { get; init; } = SpreadLayoutOptions.DefaultWidePageAspectRatioThreshold;

    /// <summary>
    /// Gets the chapter boundary transition behavior.
    /// </summary>
    public ChapterTransitionMode ChapterTransitionMode { get; init; } = ChapterTransitionMode.Interstitial;

    internal void Validate()
    {
        if (!double.IsFinite(MinZoomFactor) || MinZoomFactor <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(MinZoomFactor), MinZoomFactor, "Minimum zoom factor must be finite and positive.");
        }

        if (!double.IsFinite(MaxZoomFactor) || MaxZoomFactor < MinZoomFactor)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxZoomFactor), MaxZoomFactor, "Maximum zoom factor must be finite and greater than or equal to MinZoomFactor.");
        }

        if (!double.IsFinite(ZoomFactor) || ZoomFactor <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(ZoomFactor), ZoomFactor, "Zoom factor must be finite and positive.");
        }

        if (!double.IsFinite(WidePageAspectRatioThreshold) || WidePageAspectRatioThreshold <= 0d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(WidePageAspectRatioThreshold),
                WidePageAspectRatioThreshold,
                "Wide page aspect ratio threshold must be finite and positive.");
        }
    }
}
