using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Zero-dependency vector icon control backed by official <c>@phosphor-icons/core</c> SVG paths
/// (<c>Regular</c> default / <c>Fill</c> active state) using Avalonia 12 <see cref="GeneratedStyledPropertyAttribute"/>.
/// </summary>
public partial class MiharuIcon : Control
{
    static MiharuIcon()
    {
        AffectsRender<MiharuIcon>(KindProperty, IsFilledProperty, ForegroundProperty, TextElement.ForegroundProperty);
        AffectsMeasure<MiharuIcon>(IconSizeProperty);
    }

    /// <summary>
    /// Gets or sets the Phosphor icon identifier to render.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = MiharuIconKind.Books)]
    public partial MiharuIconKind Kind { get; set; }

    /// <summary>
    /// Gets or sets whether to render the <c>Fill</c> weight (<see langword="true"/>) or <c>Regular</c> weight (<see langword="false"/>).
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = false)]
    public partial bool IsFilled { get; set; }

    /// <summary>
    /// Gets or sets the square icon size in device-independent pixels.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 18.0)]
    public partial double IconSize { get; set; }

    /// <summary>
    /// Gets or sets the brush used to paint the vector icon. Falls back to inherited <see cref="TextElement.ForegroundProperty"/>.
    /// </summary>
    [GeneratedStyledProperty(Inherits = true)]
    public partial IBrush? Foreground { get; set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ForegroundProperty || change.Property == TextElement.ForegroundProperty)
        {
            InvalidateVisual();
        }
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e) => InvalidateVisual();

    protected override Size MeasureOverride(Size availableSize)
    {
        double size = Math.Max(0.0, IconSize);
        return new Size(
            Math.Min(size, availableSize.Width),
            Math.Min(size, availableSize.Height));
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        IBrush? brush = Foreground ?? TextElement.GetForeground(this);
        if (brush is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        Geometry geometry = PhosphorIconData.GetGeometry(Kind, IsFilled);
        double targetSize = Math.Min(Bounds.Width, Bounds.Height);
        double scale = targetSize / PhosphorIconData.ViewBoxSize;
        double offsetX = (Bounds.Width - targetSize) / 2.0;
        double offsetY = (Bounds.Height - targetSize) / 2.0;

        Matrix transform = Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, offsetY);
        using (context.PushTransform(transform))
        {
            context.DrawGeometry(brush, pen: null, geometry);
        }
    }
}
