using System.Collections.Specialized;
using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Generators;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Virtualizing responsive auto-fit grid panel that computes the optimal column count from
/// available viewport width, stretches item widths evenly across each row, and realizes/recycles
/// only visible rows (+ 1 buffer row above and below) for smooth 120Hz scrolling on large
/// manga and Pixiv grids with zero reflection (100% Native AOT compatible).
/// </summary>
public partial class ResponsiveAutoFitPanel : VirtualizingPanel
{
    private const int BufferRows = 1;
    private const double FallbackViewportHeight = 1000.0;

    private static event EventHandler<TimeSpan>? SyncedReflowPreparing;
    private static event EventHandler? SyncedReflowCancelled;

    private static readonly TimeSpan DefaultReflowDuration = TimeSpan.FromMilliseconds(280);
    private static readonly TimeSpan ReflowFadeInDuration = TimeSpan.FromMilliseconds(160);
    private static readonly QuinticEaseOut ReflowEasing = new();
    private static readonly CubicEaseOut FadeInEasing = new();

    private readonly Dictionary<int, RealizedEntry> _realized = new(48);
    private readonly Dictionary<object, Stack<Control>> _recyclePool = [];
    private readonly Dictionary<object, Rect> _preReflowBounds = new(48, ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, FlipState> _activeFlipStates = new(48, ReferenceEqualityComparer.Instance);
    private readonly List<int> _recycleScratch = new(32);

    private bool _pendingReflowAnimation;
    private TimeSpan _pendingFlipDuration = DefaultReflowDuration;
    private bool _isFlipActive;
    private long _activeFlipStartTimestamp;
    private TimeSpan _activeFlipDuration = DefaultReflowDuration;
    private int _flipGeneration;
    private int _scheduledFlipGeneration;
    private DispatcherTimer? _flipCleanupTimer;

    private ScrollContentPresenter? _animatedClipPresenter;
    private bool _hasPreReflowClipWidth;
    private double _preReflowClipWidth;
    private double _activeClipFromWidth;
    private double _activeClipToWidth;
    private double _activeClipHeight;

    private bool _isSubscribed;
    private bool _hasViewport;
    private Rect _viewport;
    private int _lastColumns = 1;
    private double _lastCellWidth = 164.0;
    private double _rowHeight;
    private double _lastTotalHeight;
    private int _lastItemCount = -1;
    private int _lastFirstRow = -1;
    private int _lastLastRow = -1;

    /// <summary>
    /// Snapshots visible Grid-mode card bounds (keyed by data item reference) and parent
    /// <see cref="ScrollContentPresenter"/> width immediately before a Sidebar width transition so
    /// the single target layout pass and compositor FLIP run on Frame 0 in lockstep.
    /// </summary>
    public static void PrepareSyncedReflow(TimeSpan duration)
    {
        SyncedReflowPreparing?.Invoke(null, duration > TimeSpan.Zero ? duration : DefaultReflowDuration);
    }

    /// <summary>
    /// Immediately cancels any active compositor FLIP and clip-size animations (e.g., on manual
    /// window border resize) so sizing returns instantaneously to layout-driven 1:1 tracking.
    /// </summary>
    public static void CancelActiveReflowAnimations()
    {
        SyncedReflowCancelled?.Invoke(null, EventArgs.Empty);
    }

    static ResponsiveAutoFitPanel()
    {
        AffectsMeasure<ResponsiveAutoFitPanel>(
            MinItemWidthProperty,
            MaxItemWidthProperty,
            ItemSpacingProperty,
            LineSpacingProperty,
            IsListModeProperty);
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

    /// <summary>
    /// When true, renders items as a single full-width virtualized list column while retaining
    /// container recycling and tail-append preservation.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = false)]
    public partial bool IsListMode { get; set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!_isSubscribed)
        {
            _isSubscribed = true;
            SyncedReflowPreparing += OnSyncedReflowPreparing;
            SyncedReflowCancelled += OnSyncedReflowCancelled;
            EffectiveViewportChanged += OnEffectiveViewportChanged;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        ClearActiveFlipAnimations();
        if (_isSubscribed)
        {
            _isSubscribed = false;
            SyncedReflowPreparing -= OnSyncedReflowPreparing;
            SyncedReflowCancelled -= OnSyncedReflowCancelled;
            EffectiveViewportChanged -= OnEffectiveViewportChanged;
        }
    }

    private void OnSyncedReflowPreparing(object? sender, TimeSpan duration)
    {
        _preReflowBounds.Clear();
        _pendingReflowAnimation = false;
        _hasPreReflowClipWidth = false;

        // Arm FLIP compositor animation exclusively in visible Grid mode (never stretch List rows).
        if (IsListMode || _realized.Count == 0 || !IsEffectivelyVisible)
        {
            return;
        }

        double midFlightProgress = 0.0;
        bool useMidFlight = false;
        if (_isFlipActive && _activeFlipDuration > TimeSpan.Zero)
        {
            double elapsedMs = Stopwatch.GetElapsedTime(_activeFlipStartTimestamp).TotalMilliseconds;
            double totalMs = _activeFlipDuration.TotalMilliseconds;
            if (elapsedMs >= 0.0 && elapsedMs < totalMs)
            {
                midFlightProgress = ReflowEasing.Ease(Math.Clamp(elapsedMs / totalMs, 0.0, 1.0));
                useMidFlight = true;
            }
        }

        foreach (RealizedEntry entry in _realized.Values)
        {
            if (entry.Item is null || !entry.Container.IsVisible)
            {
                continue;
            }

            Rect currentVisualRect;
            if (useMidFlight && _activeFlipStates.TryGetValue(entry.Item, out FlipState inFlight))
            {
                currentVisualRect = LerpRect(inFlight.From, inFlight.To, midFlightProgress);
            }
            else
            {
                currentVisualRect = entry.Container.Bounds;
            }

            if (currentVisualRect.Width > 0.5 && currentVisualRect.Height > 0.5)
            {
                _preReflowBounds[entry.Item] = currentVisualRect;
            }

            StopContainerAnimations(entry.Container);
        }

        ScrollContentPresenter? presenter = _animatedClipPresenter ?? FindAncestorScrollContentPresenter();
        if (presenter is not null && presenter.Bounds.Width > 0.5)
        {
            _animatedClipPresenter = presenter;
            _preReflowClipWidth = useMidFlight && _activeClipFromWidth > 0.5 && _activeClipToWidth > 0.5
                ? Lerp(_activeClipFromWidth, _activeClipToWidth, midFlightProgress)
                : presenter.Bounds.Width;
            _hasPreReflowClipWidth = true;
            StopPresenterSizeAnimation(presenter);
        }

        _activeFlipStates.Clear();
        _isFlipActive = false;

        if (_preReflowBounds.Count > 0)
        {
            _pendingReflowAnimation = true;
            _pendingFlipDuration = duration;
            InvalidateMeasure();
        }
    }

    private void OnSyncedReflowCancelled(object? sender, EventArgs e)
    {
        ClearActiveFlipAnimations();
    }

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        Rect nextViewport = e.EffectiveViewport;
        bool hadViewport = _hasViewport;
        _viewport = nextViewport;
        _hasViewport = nextViewport.Height > 0.5;

        if (!hadViewport && _hasViewport)
        {
            InvalidateMeasure();
            return;
        }

        if (_rowHeight <= 0.5 || _lastItemCount <= 0 || _lastColumns <= 0)
        {
            return;
        }

        double gapY = Math.Max(0.0, LineSpacing);
        (int firstRow, int lastRow) = ComputeVisibleRowRange(_lastItemCount, _lastColumns, _rowHeight, gapY);
        if (firstRow != _lastFirstRow || lastRow != _lastLastRow)
        {
            InvalidateMeasure();
        }
    }

    protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
    {
        base.OnItemsChanged(items, e);

        // Preserve existing realized containers when items are appended at the tail (e.g. Pixiv LoadMore)
        // so infinite-scroll loads never flicker or rebuild visible cards.
        bool isTailAppend = e.Action == NotifyCollectionChangedAction.Add &&
                            e.NewItems is not null &&
                            _realized.Count > 0 &&
                            e.NewStartingIndex >= (_lastLastRow + 1) * _lastColumns;

        if (!isTailAppend)
        {
            ClearActiveFlipAnimations();
            RecycleAllContainers();
            _rowHeight = 0.0;
            _lastFirstRow = -1;
            _lastLastRow = -1;
        }

        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double availableWidth = availableSize.Width;
        double gapX = Math.Max(0.0, ItemSpacing);
        double gapY = Math.Max(0.0, LineSpacing);
        IReadOnlyList<object?> items = Items;
        int itemCount = items.Count;

        if (itemCount == 0 || ItemContainerGenerator is null)
        {
            RecycleAllContainers();
            _lastItemCount = 0;
            _lastTotalHeight = 0.0;
            _lastFirstRow = -1;
            _lastLastRow = -1;
            return new Size(double.IsFinite(availableWidth) ? Math.Max(0.0, availableWidth) : 0.0, 0.0);
        }

        (int columns, double cellWidth) = ComputeLayout(availableWidth, gapX);
        bool widthChanged = Math.Abs(cellWidth - _lastCellWidth) > 0.5 || columns != _lastColumns;
        if (widthChanged)
        {
            _rowHeight = 0.0;
        }

        // Measure one probe item when row height is not yet known for the current cell width.
        if (_rowHeight <= 0.5)
        {
            Control? probe = GetOrRealizeContainer(0, items[0]);
            if (probe is not null)
            {
                probe.Measure(new Size(cellWidth, double.PositiveInfinity));
                _rowHeight = Math.Max(1.0, probe.DesiredSize.Height);
            }
            else
            {
                _rowHeight = Math.Max(1.0, cellWidth * 1.5);
            }
        }

        (int firstRow, int lastRow) = ComputeVisibleRowRange(itemCount, columns, _rowHeight, gapY);
        int firstIndex = firstRow * columns;
        int lastIndex = Math.Min(itemCount - 1, ((lastRow + 1) * columns) - 1);

        // Recycle containers that have scrolled outside the buffered viewport window.
        _recycleScratch.Clear();
        foreach (int index in _realized.Keys)
        {
            if (index < firstIndex || index > lastIndex)
            {
                _recycleScratch.Add(index);
            }
        }

        foreach (int index in _recycleScratch)
        {
            RecycleContainer(index);
        }

        // Realize and measure containers within the buffered viewport window.
        double maxMeasuredHeight = _rowHeight;
        for (int index = firstIndex; index <= lastIndex; index++)
        {
            Control? container = GetOrRealizeContainer(index, items[index]);
            if (container is null)
            {
                continue;
            }

            container.Measure(new Size(cellWidth, double.PositiveInfinity));
            if (double.IsFinite(container.DesiredSize.Height) && container.DesiredSize.Height > maxMeasuredHeight)
            {
                maxMeasuredHeight = container.DesiredSize.Height;
            }
        }

        _rowHeight = Math.Max(1.0, maxMeasuredHeight);
        int totalRows = (itemCount + columns - 1) / columns;
        double totalHeight = (totalRows * _rowHeight) + (Math.Max(0, totalRows - 1) * gapY);

        _lastColumns = columns;
        _lastCellWidth = cellWidth;
        _lastTotalHeight = Math.Max(0.0, totalHeight);
        _lastItemCount = itemCount;
        _lastFirstRow = firstRow;
        _lastLastRow = lastRow;

        double measuredWidth = double.IsFinite(availableWidth)
            ? availableWidth
            : (Math.Min(itemCount, columns) * cellWidth) + (Math.Max(0, Math.Min(itemCount, columns) - 1) * gapX);

        return new Size(Math.Max(0.0, measuredWidth), _lastTotalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double gapX = Math.Max(0.0, ItemSpacing);
        double gapY = Math.Max(0.0, LineSpacing);
        int columns = Math.Max(1, _lastColumns);
        double cellWidth = Math.Max(1.0, _lastCellWidth);
        double rowHeight = Math.Max(1.0, _rowHeight);

        if (double.IsFinite(finalSize.Width) && finalSize.Width > 0.0)
        {
            (columns, cellWidth) = ComputeLayout(finalSize.Width, gapX);
        }

        double rowStride = rowHeight + gapY;
        double colStride = cellWidth + gapX;
        bool runFlip = _pendingReflowAnimation && !IsListMode;
        TimeSpan flipDuration = _pendingFlipDuration;
        if (runFlip)
        {
            _pendingReflowAnimation = false;
            _activeFlipStates.Clear();
            _activeFlipStartTimestamp = Stopwatch.GetTimestamp();
            _activeFlipDuration = flipDuration;
            _isFlipActive = true;
            AnimateClipPresenterWidth(flipDuration);
        }

        foreach ((int index, RealizedEntry entry) in _realized)
        {
            int row = index / columns;
            int col = index % columns;
            var newRect = new Rect(col * colStride, row * rowStride, cellWidth, rowHeight);
            entry.Container.Arrange(newRect);

            if (runFlip)
            {
                AnimateContainerFlip(entry.Item, entry.Container, newRect, flipDuration);
            }
        }

        if (runFlip)
        {
            _preReflowBounds.Clear();
            _hasPreReflowClipWidth = false;
            ScheduleFlipCleanup(flipDuration);
        }

        return new Size(finalSize.Width, Math.Max(finalSize.Height, _lastTotalHeight));
    }

    private void AnimateClipPresenterWidth(TimeSpan duration)
    {
        if (!_hasPreReflowClipWidth || _animatedClipPresenter is null)
        {
            return;
        }

        double newWidth = _animatedClipPresenter.Bounds.Width;
        double newHeight = _animatedClipPresenter.Bounds.Height;
        if (newWidth <= 0.5 || newHeight <= 0.5 || Math.Abs(_preReflowClipWidth - newWidth) <= 0.5)
        {
            return;
        }

        CompositionVisual? presenterVisual = ElementComposition.GetElementVisual(_animatedClipPresenter);
        if (presenterVisual is null)
        {
            return;
        }

        _activeClipFromWidth = _preReflowClipWidth;
        _activeClipToWidth = newWidth;
        _activeClipHeight = newHeight;

        Compositor compositor = presenterVisual.Compositor;
        presenterVisual.StopAnimation("Size");

        Vector2KeyFrameAnimation sizeAnim = compositor.CreateVector2KeyFrameAnimation();
        sizeAnim.Duration = duration;
        sizeAnim.InsertKeyFrame(0f, new Vector2((float)_preReflowClipWidth, (float)newHeight));
        sizeAnim.InsertKeyFrame(1f, new Vector2((float)newWidth, (float)newHeight), ReflowEasing);
        presenterVisual.StartAnimation("Size", sizeAnim);
    }

    private void AnimateContainerFlip(object? item, Control container, Rect newRect, TimeSpan duration)
    {
        CompositionVisual? visual = ElementComposition.GetElementVisual(container);
        if (visual is null)
        {
            return;
        }

        Compositor compositor = visual.Compositor;

        if (item is not null && _preReflowBounds.TryGetValue(item, out Rect oldRect))
        {
            _activeFlipStates[item] = new FlipState(oldRect, newRect);

            double dx = oldRect.X - newRect.X;
            double dy = oldRect.Y - newRect.Y;
            double dw = Math.Abs(oldRect.Width - newRect.Width);
            double dh = Math.Abs(oldRect.Height - newRect.Height);

            if (Math.Abs(dx) <= 1.0 && Math.Abs(dy) <= 1.0 && dw <= 1.0 && dh <= 1.0)
            {
                return;
            }

            visual.StopAnimation("Offset");
            visual.StopAnimation("Scale");
            visual.CenterPoint = new Vector3D(0.0, 0.0, 0.0);

            Vector3KeyFrameAnimation offsetAnim = compositor.CreateVector3KeyFrameAnimation();
            offsetAnim.Duration = duration;
            offsetAnim.InsertKeyFrame(0f, new Vector3((float)oldRect.X, (float)oldRect.Y, 0f));
            offsetAnim.InsertKeyFrame(1f, new Vector3((float)newRect.X, (float)newRect.Y, 0f), ReflowEasing);
            visual.StartAnimation("Offset", offsetAnim);

            if (dw > 1.0 || dh > 1.0)
            {
                float sx = (float)Math.Clamp(oldRect.Width / Math.Max(1.0, newRect.Width), 0.72, 1.38);
                float sy = (float)Math.Clamp(oldRect.Height / Math.Max(1.0, newRect.Height), 0.72, 1.38);
                Vector3KeyFrameAnimation scaleAnim = compositor.CreateVector3KeyFrameAnimation();
                scaleAnim.Duration = duration;
                scaleAnim.InsertKeyFrame(0f, new Vector3(sx, sy, 1f));
                scaleAnim.InsertKeyFrame(1f, new Vector3(1f, 1f, 1f), ReflowEasing);
                visual.StartAnimation("Scale", scaleAnim);
            }
        }
        else
        {
            visual.StopAnimation("Opacity");
            ScalarKeyFrameAnimation fadeAnim = compositor.CreateScalarKeyFrameAnimation();
            fadeAnim.Duration = ReflowFadeInDuration;
            fadeAnim.InsertKeyFrame(0f, 0f);
            fadeAnim.InsertKeyFrame(1f, 1f, FadeInEasing);
            visual.StartAnimation("Opacity", fadeAnim);
        }
    }

    private void ScheduleFlipCleanup(TimeSpan duration)
    {
        int generation = ++_flipGeneration;
        _scheduledFlipGeneration = generation;
        if (_flipCleanupTimer is null)
        {
            _flipCleanupTimer = new DispatcherTimer();
            _flipCleanupTimer.Tick += (_, _) =>
            {
                _flipCleanupTimer?.Stop();
                if (_scheduledFlipGeneration == _flipGeneration)
                {
                    ClearActiveFlipAnimations();
                }
            };
        }
        else
        {
            _flipCleanupTimer.Stop();
        }

        _flipCleanupTimer.Interval = duration + TimeSpan.FromMilliseconds(20);
        _flipCleanupTimer.Start();
    }

    private void ClearActiveFlipAnimations()
    {
        _flipGeneration++;
        _flipCleanupTimer?.Stop();
        _pendingReflowAnimation = false;
        _isFlipActive = false;
        _hasPreReflowClipWidth = false;
        _activeClipFromWidth = 0.0;
        _activeClipToWidth = 0.0;
        _activeClipHeight = 0.0;
        _preReflowBounds.Clear();
        _activeFlipStates.Clear();

        if (_animatedClipPresenter is not null)
        {
            StopPresenterSizeAnimation(_animatedClipPresenter);
            _animatedClipPresenter = null;
        }

        foreach (RealizedEntry entry in _realized.Values)
        {
            StopContainerAnimations(entry.Container);
        }
    }

    private ScrollContentPresenter? FindAncestorScrollContentPresenter()
    {
        Visual? current = this.GetVisualParent();
        while (current is not null)
        {
            if (current is ScrollContentPresenter presenter)
            {
                return presenter;
            }

            current = current.GetVisualParent();
        }

        return null;
    }

    private static void StopPresenterSizeAnimation(ScrollContentPresenter presenter)
    {
        CompositionVisual? visual = ElementComposition.GetElementVisual(presenter);
        visual?.StopAnimation("Size");
    }

    private static void StopContainerAnimations(Control container)
    {
        CompositionVisual? visual = ElementComposition.GetElementVisual(container);
        if (visual is null)
        {
            return;
        }

        visual.StopAnimation("Offset");
        visual.StopAnimation("Scale");
        visual.StopAnimation("Opacity");
    }

    private static double Lerp(double from, double to, double t) => from + ((to - from) * t);

    private static Rect LerpRect(Rect from, Rect to, double t) => new(
        Lerp(from.X, to.X, t),
        Lerp(from.Y, to.Y, t),
        Lerp(from.Width, to.Width, t),
        Lerp(from.Height, to.Height, t));

    protected override Control? ContainerFromIndex(int index) =>
        _realized.TryGetValue(index, out RealizedEntry entry) ? entry.Container : null;

    protected override int IndexFromContainer(Control container)
    {
        foreach ((int index, RealizedEntry entry) in _realized)
        {
            if (ReferenceEquals(entry.Container, container))
            {
                return index;
            }
        }

        return -1;
    }

    protected override IEnumerable<Control>? GetRealizedContainers()
    {
        var list = new List<Control>(_realized.Count);
        foreach (RealizedEntry entry in _realized.Values)
        {
            list.Add(entry.Container);
        }

        return list;
    }

    protected override Control? ScrollIntoView(int index)
    {
        if (index < 0 || index >= Items.Count)
        {
            return null;
        }

        if (_realized.TryGetValue(index, out RealizedEntry existing))
        {
            existing.Container.BringIntoView();
            return existing.Container;
        }

        int columns = Math.Max(1, _lastColumns);
        double rowHeight = Math.Max(1.0, _rowHeight);
        double gapY = Math.Max(0.0, LineSpacing);
        int row = index / columns;
        double y = row * (rowHeight + gapY);
        this.BringIntoView(new Rect(0, y, Math.Max(1.0, _lastCellWidth), rowHeight));
        return ContainerFromIndex(index);
    }

    protected override IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        if (from is not Control control || Items.Count == 0)
        {
            return null;
        }

        int index = IndexFromContainer(control);
        if (index < 0)
        {
            return null;
        }

        int columns = Math.Max(1, _lastColumns);
        int target = direction switch
        {
            NavigationDirection.Left => index - 1,
            NavigationDirection.Right => index + 1,
            NavigationDirection.Up => index - columns,
            NavigationDirection.Down => index + columns,
            NavigationDirection.First => 0,
            NavigationDirection.Last => Items.Count - 1,
            _ => -1
        };

        if (target < 0 || target >= Items.Count)
        {
            return null;
        }

        return ScrollIntoView(target);
    }

    private (int FirstRow, int LastRow) ComputeVisibleRowRange(int itemCount, int columns, double rowHeight, double gapY)
    {
        int totalRows = (itemCount + columns - 1) / columns;
        if (totalRows <= 0)
        {
            return (0, 0);
        }

        double rowStride = Math.Max(1.0, rowHeight + gapY);
        double viewTop = _hasViewport ? Math.Max(0.0, _viewport.Top) : 0.0;
        double viewBottom = _hasViewport ? Math.Max(viewTop + 1.0, _viewport.Bottom) : FallbackViewportHeight;

        int firstRow = Math.Clamp((int)Math.Floor(viewTop / rowStride) - BufferRows, 0, totalRows - 1);
        int lastRow = Math.Clamp((int)Math.Ceiling(viewBottom / rowStride) + BufferRows, firstRow, totalRows - 1);
        return (firstRow, lastRow);
    }

    private Control? GetOrRealizeContainer(int index, object? item)
    {
        if (_realized.TryGetValue(index, out RealizedEntry existing))
        {
            if (ReferenceEquals(existing.Item, item))
            {
                return existing.Container;
            }

            RecycleContainer(index);
        }

        ItemContainerGenerator? generator = ItemContainerGenerator;
        if (generator is null)
        {
            return null;
        }

        Control container;
        object? recycleKey = null;
        bool needsContainer = generator.NeedsContainer(item, index, out recycleKey);

        if (!needsContainer && item is Control directControl)
        {
            container = directControl;
            if (!Children.Contains(container))
            {
                AddInternalChild(container);
            }

            container.IsVisible = true;
            _realized[index] = new RealizedEntry(item, container, null, IsGenerated: false);
            return container;
        }

        if (recycleKey is not null &&
            _recyclePool.TryGetValue(recycleKey, out Stack<Control>? pool) &&
            pool.Count > 0)
        {
            container = pool.Pop();
            generator.PrepareItemContainer(container, item, index);
            container.IsVisible = true;
        }
        else
        {
            container = generator.CreateContainer(item, index, recycleKey);
            generator.PrepareItemContainer(container, item, index);
            AddInternalChild(container);
        }

        generator.ItemContainerPrepared(container, item, index);
        _realized[index] = new RealizedEntry(item, container, recycleKey, IsGenerated: true);
        return container;
    }

    private void RecycleContainer(int index)
    {
        if (!_realized.Remove(index, out RealizedEntry entry))
        {
            return;
        }

        StopContainerAnimations(entry.Container);

        if (!entry.IsGenerated)
        {
            entry.Container.IsVisible = false;
            return;
        }

        ItemContainerGenerator?.ClearItemContainer(entry.Container);
        entry.Container.IsVisible = false;

        if (entry.RecycleKey is not null)
        {
            if (!_recyclePool.TryGetValue(entry.RecycleKey, out Stack<Control>? pool))
            {
                pool = new Stack<Control>();
                _recyclePool[entry.RecycleKey] = pool;
            }

            pool.Push(entry.Container);
        }
        else
        {
            int childIdx = Children.IndexOf(entry.Container);
            if (childIdx >= 0)
            {
                RemoveInternalChildRange(childIdx, 1);
            }
        }
    }

    private void RecycleAllContainers()
    {
        if (_realized.Count == 0)
        {
            return;
        }

        _recycleScratch.Clear();
        foreach (int index in _realized.Keys)
        {
            _recycleScratch.Add(index);
        }

        foreach (int index in _recycleScratch)
        {
            RecycleContainer(index);
        }
    }

    private (int Columns, double CellWidth) ComputeLayout(double availableWidth, double gapX)
    {
        if (IsListMode)
        {
            double width = double.IsFinite(availableWidth) && availableWidth > 0.0
                ? availableWidth
                : Math.Max(1.0, MinItemWidth);
            return (1, Math.Max(1.0, width));
        }

        double minW = Math.Max(1.0, MinItemWidth);
        double maxW = Math.Max(minW, MaxItemWidth);

        if (!double.IsFinite(availableWidth) || availableWidth <= 0.0)
        {
            return (1, minW);
        }

        int columns = Math.Max(1, (int)Math.Floor((availableWidth + gapX) / (minW + gapX)));
        double cellWidth = (availableWidth - ((columns - 1) * gapX)) / columns;

        while (cellWidth > maxW && columns < 16)
        {
            int nextColumns = columns + 1;
            double nextWidth = (availableWidth - ((nextColumns - 1) * gapX)) / nextColumns;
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

    private readonly record struct RealizedEntry(object? Item, Control Container, object? RecycleKey, bool IsGenerated);

    private readonly record struct FlipState(Rect From, Rect To);
}
