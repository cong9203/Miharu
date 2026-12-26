namespace Miharu.ReadingEngine.Layout;

/// <summary>
/// Defines how a page or spread is scaled relative to the reader viewport.
/// </summary>
public enum FitMode
{
    FitWidth = 0,
    FitHeight = 1,
    FitPage = 2,
    Original = 3
}

/// <summary>
/// Represents the computed rendered dimensions and effective scale factor for a page or spread.
/// </summary>
public readonly record struct FittedDimensions(double Width, double Height, double EffectiveScale);

/// <summary>
/// Computes scaled page or spread dimensions for supported viewport fit and zoom modes.
/// </summary>
public static class ViewportCalculator
{
    /// <summary>
    /// Calculates the fitted dimensions for content inside the given viewport dimensions and zoom factor.
    /// </summary>
    public static FittedDimensions CalculateFit(
        double contentWidth,
        double contentHeight,
        double viewportWidth,
        double viewportHeight,
        FitMode fitMode,
        double zoomFactor = 1.0)
    {
        ValidateNonNegativeFinite(contentWidth, nameof(contentWidth));
        ValidateNonNegativeFinite(contentHeight, nameof(contentHeight));
        ValidateNonNegativeFinite(viewportWidth, nameof(viewportWidth));
        ValidateNonNegativeFinite(viewportHeight, nameof(viewportHeight));

        if (!double.IsFinite(zoomFactor) || zoomFactor <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(zoomFactor), zoomFactor, "Zoom factor must be a finite positive number.");
        }

        if (contentWidth == 0d || contentHeight == 0d)
        {
            return new FittedDimensions(0d, 0d, 0d);
        }

        var baseScale = fitMode switch
        {
            FitMode.FitWidth => viewportWidth > 0d ? viewportWidth / contentWidth : 1.0,
            FitMode.FitHeight => viewportHeight > 0d ? viewportHeight / contentHeight : 1.0,
            FitMode.FitPage => viewportWidth > 0d && viewportHeight > 0d
                ? Math.Min(viewportWidth / contentWidth, viewportHeight / contentHeight)
                : 1.0,
            FitMode.Original => 1.0,
            _ => throw new ArgumentOutOfRangeException(nameof(fitMode), fitMode, "Unsupported fit mode.")
        };

        var effectiveScale = baseScale * zoomFactor;
        return new FittedDimensions(
            Width: contentWidth * effectiveScale,
            Height: contentHeight * effectiveScale,
            EffectiveScale: effectiveScale);
    }

    private static void ValidateNonNegativeFinite(double value, string parameterName)
    {
        if (!double.IsFinite(value) || value < 0d)
        {
            throw new ArgumentOutOfRangeException(parameterName, value, "Dimension must be finite and non-negative.");
        }
    }
}
