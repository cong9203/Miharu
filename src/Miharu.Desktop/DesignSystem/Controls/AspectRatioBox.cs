using Avalonia;
using Avalonia.Controls;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Lightweight layout decorator that derives its height from its allocated width using
/// <see cref="AspectRatio"/> (width / height), preserving exact 2:3 manga cover proportions
/// inside responsive stretched card grids without <c>SizeChanged</c> feedback loops.
/// </summary>
public partial class AspectRatioBox : Decorator
{
    static AspectRatioBox()
    {
        AffectsMeasure<AspectRatioBox>(AspectRatioProperty);
    }

    /// <summary>
    /// Target width-to-height ratio (defaults to 2:3 = 0.6666667).
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 2.0 / 3.0)]
    public partial double AspectRatio { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        double ratio = AspectRatio > 0.01 ? AspectRatio : (2.0 / 3.0);

        if (double.IsFinite(availableSize.Width) && availableSize.Width > 0.0)
        {
            double width = availableSize.Width;
            double height = width / ratio;
            if (double.IsFinite(availableSize.Height) && height > availableSize.Height)
            {
                height = availableSize.Height;
                width = height * ratio;
            }

            var targetSize = new Size(width, height);
            Child?.Measure(targetSize);
            return targetSize;
        }

        if (Child is not null)
        {
            Child.Measure(availableSize);
            return Child.DesiredSize;
        }

        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double ratio = AspectRatio > 0.01 ? AspectRatio : (2.0 / 3.0);
        double width = finalSize.Width;
        double height = width > 0.0 ? width / ratio : finalSize.Height;

        if (finalSize.Height > 0.0 && height > finalSize.Height)
        {
            height = finalSize.Height;
        }

        Child?.Arrange(new Rect(0.0, 0.0, width, height));
        return new Size(width, height);
    }
}
