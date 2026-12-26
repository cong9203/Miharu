namespace Miharu.ReadingEngine.Layout;

/// <summary>
/// Represents the intrinsic pixel dimensions of a page.
/// </summary>
public readonly record struct PageDimensions(int Width, int Height)
{
    /// <summary>
    /// Gets a value indicating whether both width and height are known positive values.
    /// </summary>
    public bool IsKnown => Width > 0 && Height > 0;

    /// <summary>
    /// Gets the width-to-height aspect ratio, or <c>0</c> if dimensions are unknown.
    /// </summary>
    public double AspectRatio => IsKnown ? (double)Width / Height : 0d;

    /// <summary>
    /// Determines whether this page is wide/landscape relative to the specified aspect ratio threshold.
    /// </summary>
    public bool IsWide(double threshold = SpreadLayoutOptions.DefaultWidePageAspectRatioThreshold)
    {
        if (!double.IsFinite(threshold) || threshold <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(threshold), threshold, "Aspect ratio threshold must be a finite positive number.");
        }

        return IsKnown && AspectRatio > threshold;
    }
}
