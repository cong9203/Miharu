using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Lightweight, Native AOT-safe, Zero-Theme circular arc loading spinner with
/// zero per-frame allocations at 120Hz and strict 0% idle CPU/GPU usage whenever
/// hidden (<c>!IsEffectivelyVisible</c>) or detached from the visual tree.
/// </summary>
public partial class LoadingSpinner : Control
{
    private const double DegreesPerSecond = 360.0 / 0.85;
    private const double ArcSweepRadians = Math.PI * 1.5; // 270 degrees

    private TopLevel? _topLevel;
    private bool _isAttached;
    private bool _isTicking;
    private long _lastTickTimestamp;
    private double _angleDegrees;

    // Cached drawing primitives (zero allocations per 120Hz frame).
    private StreamGeometry? _arcGeometry;
    private Pen? _arcPen;
    private Pen? _trackPen;
    private IBrush? _cachedBrush;
    private double _cachedSize = -1.0;
    private double _cachedStroke = -1.0;

    static LoadingSpinner()
    {
        AffectsMeasure<LoadingSpinner>(SizeProperty);
        AffectsRender<LoadingSpinner>(
            SizeProperty,
            StrokeThicknessProperty,
            ForegroundProperty,
            TextElement.ForegroundProperty,
            TrackOpacityProperty);
    }

    /// <summary>
    /// Gets or sets the square diameter of the spinner in device-independent pixels.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 16.0)]
    public partial double Size { get; set; }

    /// <summary>
    /// Gets or sets the stroke thickness of the track and arc in device-independent pixels.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 2.0)]
    public partial double StrokeThickness { get; set; }

    /// <summary>
    /// Gets or sets the arc foreground brush. Falls back to inherited <see cref="TextElement.ForegroundProperty"/>.
    /// </summary>
    [GeneratedStyledProperty(Inherits = true)]
    public partial IBrush? Foreground { get; set; }

    /// <summary>
    /// Gets or sets the opacity of the subtle full-circle background track (<c>0..1</c>).
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 0.20)]
    public partial double TrackOpacity { get; set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        _topLevel = TopLevel.GetTopLevel(this);
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _isAttached = false;
        _isTicking = false;
        _lastTickTimestamp = 0;
        _topLevel = null;
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ForegroundProperty ||
            change.Property == TextElement.ForegroundProperty ||
            change.Property == StrokeThicknessProperty)
        {
            InvalidatePenCache();
        }
        else if (change.Property == SizeProperty)
        {
            InvalidateGeometryAndPenCache();
        }
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        InvalidatePenCache();
        InvalidateVisual();
    }

    private void InvalidatePenCache()
    {
        _arcPen = null;
        _trackPen = null;
        _cachedBrush = null;
        _cachedStroke = -1.0;
    }

    private void InvalidateGeometryAndPenCache()
    {
        _arcGeometry = null;
        _cachedSize = -1.0;
        InvalidatePenCache();
    }

    private void EnsureRenderResources(double targetSize, double stroke, IBrush brush)
    {
        double radius = Math.Max(0.5, (targetSize - stroke) / 2.0);
        double center = targetSize / 2.0;

        if (_arcGeometry is null ||
            Math.Abs(_cachedSize - targetSize) > 0.01 ||
            Math.Abs(_cachedStroke - stroke) > 0.01)
        {
            var geometry = new StreamGeometry();
            using (StreamGeometryContext ctx = geometry.Open())
            {
                double startAngle = -Math.PI / 2.0;
                double endAngle = startAngle + ArcSweepRadians;

                var startPoint = new Point(
                    center + (radius * Math.Cos(startAngle)),
                    center + (radius * Math.Sin(startAngle)));
                var endPoint = new Point(
                    center + (radius * Math.Cos(endAngle)),
                    center + (radius * Math.Sin(endAngle)));

                ctx.BeginFigure(startPoint, isFilled: false);
                ctx.ArcTo(
                    endPoint,
                    new Size(radius, radius),
                    rotationAngle: 0.0,
                    isLargeArc: true,
                    sweepDirection: SweepDirection.Clockwise);
                ctx.EndFigure(isClosed: false);
            }

            _arcGeometry = geometry;
            _cachedSize = targetSize;
        }

        if (_arcPen is null ||
            _trackPen is null ||
            !ReferenceEquals(_cachedBrush, brush) ||
            Math.Abs(_cachedStroke - stroke) > 0.01)
        {
            _cachedBrush = brush;
            _cachedStroke = stroke;
            _arcPen = new Pen(brush, stroke, lineCap: PenLineCap.Round);
            _trackPen = new Pen(brush, stroke);
        }
    }

    private void EnsureTicking()
    {
        if (_isTicking || !_isAttached || !IsEffectivelyVisible)
        {
            return;
        }

        _topLevel ??= TopLevel.GetTopLevel(this);
        if (_topLevel is null)
        {
            return;
        }

        _isTicking = true;
        _lastTickTimestamp = Stopwatch.GetTimestamp();
        _topLevel.RequestAnimationFrame(OnAnimationFrame);
    }

    private void OnAnimationFrame(TimeSpan _)
    {
        if (!_isAttached || !IsEffectivelyVisible || _topLevel is null)
        {
            _isTicking = false;
            _lastTickTimestamp = 0;
            return;
        }

        long now = Stopwatch.GetTimestamp();
        if (_lastTickTimestamp != 0)
        {
            double deltaSeconds = Math.Clamp(
                Stopwatch.GetElapsedTime(_lastTickTimestamp, now).TotalSeconds,
                0.0,
                0.1);
            _angleDegrees = (_angleDegrees + (deltaSeconds * DegreesPerSecond)) % 360.0;
        }

        _lastTickTimestamp = now;
        InvalidateVisual();
        _topLevel.RequestAnimationFrame(OnAnimationFrame);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double size = Math.Max(0.0, Size);
        return new Size(
            Math.Min(size, availableSize.Width),
            Math.Min(size, availableSize.Height));
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        if (!_isAttached || !IsEffectivelyVisible)
        {
            return;
        }

        IBrush? brush = Foreground ?? TextElement.GetForeground(this);
        if (brush is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        double targetSize = Math.Min(Bounds.Width, Bounds.Height);
        double stroke = Math.Clamp(StrokeThickness, 1.0, Math.Max(1.0, targetSize / 3.0));
        EnsureRenderResources(targetSize, stroke, brush);

        double offsetX = (Bounds.Width - targetSize) / 2.0;
        double offsetY = (Bounds.Height - targetSize) / 2.0;
        double center = targetSize / 2.0;
        double radius = Math.Max(0.5, (targetSize - stroke) / 2.0);
        double trackOpacity = Math.Clamp(TrackOpacity, 0.0, 1.0);

        using (context.PushTransform(Matrix.CreateTranslation(offsetX, offsetY)))
        {
            if (trackOpacity > 0.001 && _trackPen is not null)
            {
                using (context.PushOpacity(trackOpacity))
                {
                    context.DrawEllipse(brush: null, _trackPen, new Point(center, center), radius, radius);
                }
            }

            if (_arcGeometry is not null && _arcPen is not null)
            {
                double radians = _angleDegrees * (Math.PI / 180.0);
                Matrix rotation =
                    Matrix.CreateTranslation(-center, -center) *
                    Matrix.CreateRotation(radians) *
                    Matrix.CreateTranslation(center, center);

                using (context.PushTransform(rotation))
                {
                    context.DrawGeometry(brush: null, _arcPen, _arcGeometry);
                }
            }
        }

        EnsureTicking();
    }
}
