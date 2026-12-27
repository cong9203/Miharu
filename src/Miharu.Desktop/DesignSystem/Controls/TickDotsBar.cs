using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Renders subtle evenly-spaced circular tick dots directly beneath a discrete linear <see cref="Slider"/>,
/// aligned to the thumb's center across <see cref="Minimum"/>..<see cref="Maximum"/>.
/// </summary>
public partial class TickDotsBar : Control
{
    static TickDotsBar()
    {
        AffectsRender<TickDotsBar>(
            MinimumProperty,
            MaximumProperty,
            TickFrequencyProperty,
            ReservedSpaceProperty,
            DotDiameterProperty,
            TickFillProperty);
    }

    [GeneratedStyledProperty(DefaultValue = 0.0)]
    public partial double Minimum { get; set; }

    [GeneratedStyledProperty(DefaultValue = 5.0)]
    public partial double Maximum { get; set; }

    [GeneratedStyledProperty(DefaultValue = 1.0)]
    public partial double TickFrequency { get; set; }

    [GeneratedStyledProperty(DefaultValue = 30.0)]
    public partial double ReservedSpace { get; set; }

    [GeneratedStyledProperty(DefaultValue = 3.0)]
    public partial double DotDiameter { get; set; }

    [GeneratedStyledProperty]
    public partial IBrush? TickFill { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : 160.0;
        double height = Math.Max(DotDiameter + 2.0, 6.0);
        return new Size(width, height);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        IBrush? fill = TickFill;
        if (fill is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        double range = Maximum - Minimum;
        double frequency = TickFrequency;
        if (range <= 0 || frequency <= 0 || !double.IsFinite(range) || !double.IsFinite(frequency))
        {
            return;
        }

        int intervals = (int)Math.Round(range / frequency);
        if (intervals <= 0)
        {
            return;
        }

        double reserved = Math.Clamp(ReservedSpace, 0.0, Bounds.Width);
        double startX = reserved / 2.0;
        double usableWidth = Math.Max(0.0, Bounds.Width - reserved);
        double radius = Math.Max(1.0, DotDiameter / 2.0);
        double centerY = Bounds.Height / 2.0;

        for (int i = 0; i <= intervals; i++)
        {
            double ratio = (double)i / intervals;
            double x = startX + (usableWidth * ratio);
            context.DrawEllipse(fill, pen: null, new Point(x, centerY), radius, radius);
        }
    }
}
