using Avalonia;
using Avalonia.Controls;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Responsive auto-fit grid panel that computes the optimal column count from available viewport
/// width and stretches item widths evenly so every row fills 100% of horizontal width with zero
/// awkward trailing gap on the right.
/// </summary>
public partial class ResponsiveAutoFitPanel : Panel
{
    private static bool s_isGlobalLayoutDeferred;
    private static event EventHandler? GlobalLayoutDeferralEnded;

    private readonly List<Control> _rowBuffer = new(16);
    private bool _isSubscribed;
    private bool _hasCachedLayout;
    private int _lastColumns = 1;
    private double _lastCellWidth = 164.0;
    private double _lastTotalHeight;
    private int _lastChildCount = -1;

    /// <summary>
    /// Temporarily defers full child re-measurement across active grids during short shell width
    /// animations (such as Sidebar collapse/expand) so cards settle in one single clean layout pass
    /// instead of re-measuring and resampling covers on every animation frame.
    /// </summary>
    public static void SetGlobalLayoutDeferred(bool deferred)
    {
        if (s_isGlobalLayoutDeferred == deferred)
        {
            return;
        }

        s_isGlobalLayoutDeferred = deferred;
        if (!deferred)
        {
            GlobalLayoutDeferralEnded?.Invoke(null, EventArgs.Empty);
        }
    }

    static ResponsiveAutoFitPanel()
    {
        AffectsMeasure<ResponsiveAutoFitPanel>(
            MinItemWidthProperty,
            MaxItemWidthProperty,
            ItemSpacingProperty,
            LineSpacingProperty);
    }

    /// <summary>
    /// Minimum preferred item width in DIPs before reducing column count.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 164.0)]
    public partial double MinItemWidth { get; set; }

    /// <summary>
    /// Maximum preferred item width in DIPs before increasing column count (or clamping single-column items).
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 216.0)]
    public partial double MaxItemWidth { get; set; }

    /// <summary>
    /// Horizontal spacing between columns in DIPs.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 16.0)]
    public partial double ItemSpacing { get; set; }

    /// <summary>
    /// Vertical spacing between rows in DIPs.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 16.0)]
    public partial double LineSpacing { get; set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!_isSubscribed)
        {
            _isSubscribed = true;
            GlobalLayoutDeferralEnded += OnGlobalLayoutDeferralEnded;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_isSubscribed)
        {
            _isSubscribed = false;
            GlobalLayoutDeferralEnded -= OnGlobalLayoutDeferralEnded;
        }
    }

    private void OnGlobalLayoutDeferralEnded(object? sender, EventArgs e)
    {
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double availableWidth = availableSize.Width;
        double gapX = Math.Max(0.0, ItemSpacing);
        double gapY = Math.Max(0.0, LineSpacing);

        if (s_isGlobalLayoutDeferred && _hasCachedLayout && Children.Count == _lastChildCount)
        {
            double deferredWidth = double.IsFinite(availableWidth) ? Math.Max(0.0, availableWidth) : _lastColumns * _lastCellWidth;
            return new Size(deferredWidth, _lastTotalHeight);
        }

        (int columns, double cellWidth) = ComputeLayout(availableWidth, gapX);

        double totalHeight = 0.0;
        double currentRowHeight = 0.0;
        int col = 0;
        int visibleCount = 0;

        foreach (Control child in Children)
        {
            if (!child.IsVisible)
            {
                continue;
            }

            visibleCount++;
            child.Measure(new Size(cellWidth, double.PositiveInfinity));
            currentRowHeight = Math.Max(currentRowHeight, child.DesiredSize.Height);
            col++;

            if (col >= columns)
            {
                if (totalHeight > 0.0)
                {
                    totalHeight += gapY;
                }

                totalHeight += currentRowHeight;
                currentRowHeight = 0.0;
                col = 0;
            }
        }

        if (col > 0)
        {
            if (totalHeight > 0.0)
            {
                totalHeight += gapY;
            }

            totalHeight += currentRowHeight;
        }

        _hasCachedLayout = true;
        _lastColumns = columns;
        _lastCellWidth = cellWidth;
        _lastTotalHeight = Math.Max(0.0, totalHeight);
        _lastChildCount = Children.Count;

        double measuredWidth = double.IsFinite(availableWidth)
            ? availableWidth
            : visibleCount == 0
                ? 0.0
                : Math.Min(visibleCount, columns) * cellWidth + Math.Max(0, Math.Min(visibleCount, columns) - 1) * gapX;

        return new Size(Math.Max(0.0, measuredWidth), _lastTotalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double gapX = Math.Max(0.0, ItemSpacing);
        double gapY = Math.Max(0.0, LineSpacing);
        (int columns, double cellWidth) = s_isGlobalLayoutDeferred && _hasCachedLayout
            ? (_lastColumns, _lastCellWidth)
            : ComputeLayout(finalSize.Width, gapX);

        _rowBuffer.Clear();
        double y = 0.0;
        double currentRowHeight = 0.0;

        foreach (Control child in Children)
        {
            if (!child.IsVisible)
            {
                continue;
            }

            _rowBuffer.Add(child);
            currentRowHeight = Math.Max(currentRowHeight, child.DesiredSize.Height);

            if (_rowBuffer.Count >= columns)
            {
                ArrangeRow(_rowBuffer, y, cellWidth, currentRowHeight, gapX);
                y += currentRowHeight + gapY;
                _rowBuffer.Clear();
                currentRowHeight = 0.0;
            }
        }

        if (_rowBuffer.Count > 0)
        {
            ArrangeRow(_rowBuffer, y, cellWidth, currentRowHeight, gapX);
            y += currentRowHeight;
            _rowBuffer.Clear();
        }

        return new Size(finalSize.Width, Math.Max(finalSize.Height, y));
    }

    private static void ArrangeRow(
        List<Control> row,
        double y,
        double cellWidth,
        double rowHeight,
        double gapX)
    {
        double x = 0.0;
        foreach (Control child in row)
        {
            child.Arrange(new Rect(x, y, cellWidth, rowHeight));
            x += cellWidth + gapX;
        }
    }

    private (int Columns, double CellWidth) ComputeLayout(double availableWidth, double gapX)
    {
        double minW = Math.Max(1.0, MinItemWidth);
        double maxW = Math.Max(minW, MaxItemWidth);

        if (!double.IsFinite(availableWidth) || availableWidth <= 0.0)
        {
            return (1, minW);
        }

        int columns = Math.Max(1, (int)Math.Floor((availableWidth + gapX) / (minW + gapX)));
        double cellWidth = (availableWidth - (columns - 1) * gapX) / columns;

        while (cellWidth > maxW && columns < 16)
        {
            int nextColumns = columns + 1;
            double nextWidth = (availableWidth - (nextColumns - 1) * gapX) / nextColumns;
            if (nextWidth >= minW * 0.88)
            {
                columns = nextColumns;
                cellWidth = nextWidth;
            }
            else
            {
                break;
            }
        }

        if (columns == 1)
        {
            cellWidth = Math.Min(availableWidth, maxW);
        }

        return (columns, Math.Max(1.0, cellWidth));
    }
}
