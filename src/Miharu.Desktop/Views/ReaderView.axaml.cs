using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Miharu.Core.Models;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop.Views;

public partial class ReaderView : UserControl
{
    private const double WebtoonKeyScrollStep = 180.0;
    private const double ThumbnailWheelStep = 110.0;
    private const double TopHudMaxWidthDefault = 860.0;
    private static readonly TimeSpan HudAutoHideDelay = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan HudMotionDuration = TimeSpan.FromMilliseconds(170);
    private static readonly TimeSpan HudSettleDelay = TimeSpan.FromMilliseconds(185);
    private static readonly TimeSpan DrawerMotionDuration = TimeSpan.FromMilliseconds(185);
    private static readonly TimeSpan DrawerSettleDelay = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan StripMotionDuration = TimeSpan.FromMilliseconds(160);
    private static readonly TimeSpan StripSettleDelay = TimeSpan.FromMilliseconds(175);

    private static readonly TransformOperations TopHudHiddenTransform = TransformOperations.Parse("translateY(-10px)");
    private static readonly TransformOperations BottomHudHiddenTransform = TransformOperations.Parse("translateY(10px)");
    private static readonly TransformOperations DrawerHiddenTransform = TransformOperations.Parse("translateX(24px)");
    private static readonly TransformOperations StripHiddenTransform = TransformOperations.Parse("translateY(12px)");
    private static readonly TransformOperations IdentityTransform = TransformOperations.Parse("translateX(0px) translateY(0px)");

    private readonly DispatcherTimer _hudHideTimer;
    private readonly DispatcherTimer _hudSettleTimer;
    private readonly DispatcherTimer _drawerSettleTimer;
    private readonly DispatcherTimer _stripSettleTimer;

    private ReaderViewModel? _viewModel;
    private ScrollViewer? _thumbnailScrollViewer;
    private bool _isPointerOverHud;
    private bool _isAttached;

    private int _hudAnimGeneration;
    private int _scheduledHudGeneration;
    private bool _hudTargetVisible = true;

    private int _drawerAnimGeneration;
    private int _scheduledDrawerGeneration;
    private bool _drawerTargetVisible;

    private int _stripAnimGeneration;
    private int _scheduledStripGeneration;
    private bool _stripTargetVisible;

    public ReaderView()
    {
        InitializeComponent();

        _hudHideTimer = new DispatcherTimer { Interval = HudAutoHideDelay };
        _hudHideTimer.Tick += OnHudHideTimerTick;

        _hudSettleTimer = new DispatcherTimer { Interval = HudSettleDelay };
        _hudSettleTimer.Tick += OnHudSettleTimerTick;

        _drawerSettleTimer = new DispatcherTimer { Interval = DrawerSettleDelay };
        _drawerSettleTimer.Tick += OnDrawerSettleTimerTick;

        _stripSettleTimer = new DispatcherTimer { Interval = StripSettleDelay };
        _stripSettleTimer.Tick += OnStripSettleTimerTick;

        PART_ReaderCanvas.EdgeRevealRequested += OnCanvasEdgeRevealRequested;

        PART_TopHud.PointerEntered += OnHudPointerEntered;
        PART_TopHud.PointerExited += OnHudPointerExited;
        PART_BottomHud.PointerEntered += OnHudPointerEntered;
        PART_BottomHud.PointerExited += OnHudPointerExited;
        PART_ThumbnailStrip.PointerEntered += OnHudPointerEntered;
        PART_ThumbnailStrip.PointerExited += OnHudPointerExited;
        PART_SettingsDrawer.PointerEntered += OnHudPointerEntered;
        PART_SettingsDrawer.PointerExited += OnHudPointerExited;

        PART_ThumbnailListBox.ContainerPrepared += OnThumbnailContainerPrepared;
        PART_ThumbnailListBox.ContainerClearing += OnThumbnailContainerClearing;
        PART_ThumbnailListBox.TemplateApplied += OnThumbnailListBoxTemplateApplied;

        AddHandler(KeyDownEvent, OnReaderKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateTopHudMaxWidth();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        AttachViewModel(DataContext as ReaderViewModel);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        UpdateTopHudMaxWidth();
        FocusReaderCanvasDeferred();
        RestartHudTimer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _isAttached = false;
        _hudHideTimer.Stop();
        _hudSettleTimer.Stop();
        _drawerSettleTimer.Stop();
        _stripSettleTimer.Stop();
        _hudAnimGeneration++;
        _drawerAnimGeneration++;
        _stripAnimGeneration++;
        AttachViewModel(null);
    }

    private void UpdateTopHudMaxWidth()
    {
        if (double.IsFinite(Bounds.Width) && Bounds.Width > 0)
        {
            PART_TopHud.MaxWidth = Math.Clamp(Bounds.Width - 32.0, 320.0, TopHudMaxWidthDefault);
        }
    }

    private void AttachViewModel(ReaderViewModel? viewModel)
    {
        if (ReferenceEquals(_viewModel, viewModel))
        {
            return;
        }

        if (_viewModel is not null)
        {
            _viewModel.HudActivityDetected -= OnViewModelHudActivity;
            _viewModel.ThumbnailScrollToPageRequested -= OnThumbnailScrollToPageRequested;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = viewModel;

        if (_viewModel is not null)
        {
            _viewModel.HudActivityDetected += OnViewModelHudActivity;
            _viewModel.ThumbnailScrollToPageRequested += OnThumbnailScrollToPageRequested;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;

            ApplyHudVisibility(_viewModel.IsHudVisible, immediate: true);
            ApplyDrawerVisibility(_viewModel.IsSettingsOpen, immediate: true);
            ApplyStripVisibility(_viewModel.IsThumbnailStripOpen, immediate: true);
            RestartHudTimer();
        }
    }

    private void OnViewModelHudActivity(object? sender, EventArgs e) => RestartHudTimer();

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        if (e.PropertyName == nameof(ReaderViewModel.IsSettingsOpen))
        {
            ApplyDrawerVisibility(_viewModel.IsSettingsOpen, immediate: false);
            if (_viewModel.IsSettingsOpen)
            {
                _hudHideTimer.Stop();
            }
            else
            {
                FocusReaderCanvasDeferred();
                RestartHudTimer();
            }
        }
        else if (e.PropertyName == nameof(ReaderViewModel.IsThumbnailStripOpen))
        {
            ApplyStripVisibility(_viewModel.IsThumbnailStripOpen, immediate: false);
            if (_viewModel.IsThumbnailStripOpen)
            {
                _hudHideTimer.Stop();
                FocusReaderCanvasDeferred();
            }
            else
            {
                FocusReaderCanvasDeferred();
                RestartHudTimer();
            }
        }
        else if (e.PropertyName == nameof(ReaderViewModel.IsAnyTopMenuOpen))
        {
            if (_viewModel.IsAnyTopMenuOpen)
            {
                _hudHideTimer.Stop();
            }
            else
            {
                RestartHudTimer();
            }
        }
        else if (e.PropertyName == nameof(ReaderViewModel.IsHudVisible) ||
                 e.PropertyName == nameof(ReaderViewModel.IsHudAutoHideEnabled))
        {
            if (e.PropertyName == nameof(ReaderViewModel.IsHudVisible))
            {
                ApplyHudVisibility(_viewModel.IsHudVisible, immediate: false);
            }

            if (_viewModel.IsHudVisible && _viewModel.IsHudAutoHideEnabled)
            {
                RestartHudTimer();
            }
            else
            {
                _hudHideTimer.Stop();
            }
        }
    }

    private void ApplyHudVisibility(bool visible, bool immediate)
    {
        _hudTargetVisible = visible;
        int generation = ++_hudAnimGeneration;
        _hudSettleTimer.Stop();

        if (immediate || !_isAttached)
        {
            PART_TopHud.Transitions = null;
            PART_BottomHud.Transitions = null;
            PART_TopHud.RenderTransform = null;
            PART_BottomHud.RenderTransform = null;
            PART_TopHud.Opacity = visible ? 1.0 : 0.0;
            PART_BottomHud.Opacity = visible ? 1.0 : 0.0;
            PART_TopHud.IsHitTestVisible = visible;
            PART_BottomHud.IsHitTestVisible = visible;
            PART_TopHud.IsBlurEnabled = visible;
            PART_BottomHud.IsBlurEnabled = visible;
            PART_TopHud.IsVisible = visible;
            PART_BottomHud.IsVisible = visible;
            return;
        }

        if (visible)
        {
            bool startingFromHidden = !PART_TopHud.IsVisible;
            PART_TopHud.IsVisible = true;
            PART_BottomHud.IsVisible = true;
            PART_TopHud.IsHitTestVisible = true;
            PART_BottomHud.IsHitTestVisible = true;
            PART_TopHud.IsBlurEnabled = true;
            PART_BottomHud.IsBlurEnabled = true;

            if (startingFromHidden)
            {
                PART_TopHud.Transitions = null;
                PART_BottomHud.Transitions = null;
                PART_TopHud.Opacity = 0.0;
                PART_BottomHud.Opacity = 0.0;
                PART_TopHud.RenderTransform = TopHudHiddenTransform;
                PART_BottomHud.RenderTransform = BottomHudHiddenTransform;
            }
        }
        else
        {
            // Click-through immediately even mid-fade; keep blur alive until fade completes to avoid pop.
            PART_TopHud.IsHitTestVisible = false;
            PART_BottomHud.IsHitTestVisible = false;
        }

        _scheduledHudGeneration = generation;
        ScheduleAnimationFrame(() =>
        {
            if (generation != _hudAnimGeneration || !_isAttached)
            {
                return;
            }

            PART_TopHud.Transitions = CreateFadeSlideTransitions(HudMotionDuration);
            PART_BottomHud.Transitions = CreateFadeSlideTransitions(HudMotionDuration);

            if (visible)
            {
                PART_TopHud.Opacity = 1.0;
                PART_BottomHud.Opacity = 1.0;
                PART_TopHud.RenderTransform = IdentityTransform;
                PART_BottomHud.RenderTransform = IdentityTransform;
            }
            else
            {
                PART_TopHud.Opacity = 0.0;
                PART_BottomHud.Opacity = 0.0;
                PART_TopHud.RenderTransform = TopHudHiddenTransform;
                PART_BottomHud.RenderTransform = BottomHudHiddenTransform;
            }

            _hudSettleTimer.Stop();
            _hudSettleTimer.Start();
        });
    }

    private void OnHudSettleTimerTick(object? sender, EventArgs e)
    {
        _hudSettleTimer.Stop();
        if (_scheduledHudGeneration != _hudAnimGeneration)
        {
            return;
        }

        PART_TopHud.Transitions = null;
        PART_BottomHud.Transitions = null;
        PART_TopHud.RenderTransform = null;
        PART_BottomHud.RenderTransform = null;

        if (!_hudTargetVisible)
        {
            PART_TopHud.IsBlurEnabled = false;
            PART_BottomHud.IsBlurEnabled = false;
            PART_TopHud.IsVisible = false;
            PART_BottomHud.IsVisible = false;
        }
    }

    private void ApplyDrawerVisibility(bool visible, bool immediate)
    {
        _drawerTargetVisible = visible;
        int generation = ++_drawerAnimGeneration;
        _drawerSettleTimer.Stop();

        if (immediate || !_isAttached)
        {
            PART_SettingsDrawer.Transitions = null;
            PART_SettingsDrawer.RenderTransform = null;
            PART_SettingsDrawer.Opacity = visible ? 1.0 : 0.0;
            PART_SettingsDrawer.IsHitTestVisible = visible;
            PART_SettingsDrawer.IsBlurEnabled = visible;
            PART_SettingsDrawer.IsVisible = visible;
            return;
        }

        if (visible)
        {
            bool startingFromHidden = !PART_SettingsDrawer.IsVisible;
            PART_SettingsDrawer.IsVisible = true;
            PART_SettingsDrawer.IsHitTestVisible = true;
            PART_SettingsDrawer.IsBlurEnabled = true;
            if (startingFromHidden)
            {
                PART_SettingsDrawer.Transitions = null;
                PART_SettingsDrawer.Opacity = 0.0;
                PART_SettingsDrawer.RenderTransform = DrawerHiddenTransform;
            }
        }
        else
        {
            PART_SettingsDrawer.IsHitTestVisible = false;
        }

        _scheduledDrawerGeneration = generation;
        ScheduleAnimationFrame(() =>
        {
            if (generation != _drawerAnimGeneration || !_isAttached)
            {
                return;
            }

            PART_SettingsDrawer.Transitions = CreateFadeSlideTransitions(DrawerMotionDuration);
            PART_SettingsDrawer.Opacity = visible ? 1.0 : 0.0;
            PART_SettingsDrawer.RenderTransform = visible ? IdentityTransform : DrawerHiddenTransform;

            _drawerSettleTimer.Stop();
            _drawerSettleTimer.Start();
        });
    }

    private void OnDrawerSettleTimerTick(object? sender, EventArgs e)
    {
        _drawerSettleTimer.Stop();
        if (_scheduledDrawerGeneration != _drawerAnimGeneration)
        {
            return;
        }

        PART_SettingsDrawer.Transitions = null;
        PART_SettingsDrawer.RenderTransform = null;

        if (!_drawerTargetVisible)
        {
            PART_SettingsDrawer.IsBlurEnabled = false;
            PART_SettingsDrawer.IsVisible = false;
        }
    }

    private void ApplyStripVisibility(bool visible, bool immediate)
    {
        _stripTargetVisible = visible;
        int generation = ++_stripAnimGeneration;
        _stripSettleTimer.Stop();

        if (immediate || !_isAttached)
        {
            PART_ThumbnailStrip.Transitions = null;
            PART_ThumbnailStrip.RenderTransform = null;
            PART_ThumbnailStrip.Opacity = visible ? 1.0 : 0.0;
            PART_ThumbnailStrip.IsHitTestVisible = visible;
            PART_ThumbnailStrip.IsBlurEnabled = visible;
            PART_ThumbnailStrip.IsVisible = visible;
            return;
        }

        if (visible)
        {
            bool startingFromHidden = !PART_ThumbnailStrip.IsVisible;
            PART_ThumbnailStrip.IsVisible = true;
            PART_ThumbnailStrip.IsHitTestVisible = true;
            PART_ThumbnailStrip.IsBlurEnabled = true;
            if (startingFromHidden)
            {
                PART_ThumbnailStrip.Transitions = null;
                PART_ThumbnailStrip.Opacity = 0.0;
                PART_ThumbnailStrip.RenderTransform = StripHiddenTransform;
            }
        }
        else
        {
            PART_ThumbnailStrip.IsHitTestVisible = false;
        }

        _scheduledStripGeneration = generation;
        ScheduleAnimationFrame(() =>
        {
            if (generation != _stripAnimGeneration || !_isAttached)
            {
                return;
            }

            PART_ThumbnailStrip.Transitions = CreateFadeSlideTransitions(StripMotionDuration);
            PART_ThumbnailStrip.Opacity = visible ? 1.0 : 0.0;
            PART_ThumbnailStrip.RenderTransform = visible ? IdentityTransform : StripHiddenTransform;

            _stripSettleTimer.Stop();
            _stripSettleTimer.Start();
        });
    }

    private void OnStripSettleTimerTick(object? sender, EventArgs e)
    {
        _stripSettleTimer.Stop();
        if (_scheduledStripGeneration != _stripAnimGeneration)
        {
            return;
        }

        PART_ThumbnailStrip.Transitions = null;
        PART_ThumbnailStrip.RenderTransform = null;

        if (!_stripTargetVisible)
        {
            PART_ThumbnailStrip.IsBlurEnabled = false;
            PART_ThumbnailStrip.IsVisible = false;
        }
    }

    private void ScheduleAnimationFrame(Action action)
    {
        TopLevel? topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is not null)
        {
            topLevel.RequestAnimationFrame(_ => action());
        }
        else
        {
            Dispatcher.UIThread.Post(action, DispatcherPriority.Render);
        }
    }

    private static Transitions CreateFadeSlideTransitions(TimeSpan duration) =>
    [
        new DoubleTransition
        {
            Property = OpacityProperty,
            Duration = duration,
            Easing = new CubicEaseOut()
        },
        new TransformOperationsTransition
        {
            Property = RenderTransformProperty,
            Duration = duration,
            Easing = new CubicEaseOut()
        }
    ];

    private void OnCanvasEdgeRevealRequested(object? sender, EventArgs e)
    {
        _viewModel?.RevealHud();
        RestartHudTimer();
    }

    private void OnHudPointerEntered(object? sender, PointerEventArgs e)
    {
        _isPointerOverHud = true;
        _hudHideTimer.Stop();
    }

    private void OnHudPointerExited(object? sender, PointerEventArgs e)
    {
        _isPointerOverHud = false;
        RestartHudTimer();
    }

    private void OnHudHideTimerTick(object? sender, EventArgs e)
    {
        _hudHideTimer.Stop();
        if (_isPointerOverHud ||
            _viewModel is null ||
            !_viewModel.IsHudAutoHideEnabled ||
            _viewModel.IsSettingsOpen ||
            _viewModel.IsThumbnailStripOpen ||
            _viewModel.IsAnyTopMenuOpen ||
            _viewModel.IsShowingInterstitial)
        {
            return;
        }

        _viewModel.HideHud();
    }

    private void RestartHudTimer()
    {
        _hudHideTimer.Stop();
        if (_viewModel is null ||
            !_viewModel.IsHudAutoHideEnabled ||
            !_viewModel.IsHudVisible ||
            _viewModel.IsSettingsOpen ||
            _viewModel.IsThumbnailStripOpen ||
            _viewModel.IsAnyTopMenuOpen ||
            _viewModel.IsShowingInterstitial ||
            _isPointerOverHud)
        {
            return;
        }

        _hudHideTimer.Start();
    }

    private void OnThumbnailListBoxTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        if (_thumbnailScrollViewer is not null)
        {
            _thumbnailScrollViewer.RemoveHandler(InputElement.PointerWheelChangedEvent, OnThumbnailPointerWheelChanged);
        }

        _thumbnailScrollViewer = e.NameScope.Find<ScrollViewer>("PART_ThumbnailScrollViewer");
        if (_thumbnailScrollViewer is not null)
        {
            _thumbnailScrollViewer.AddHandler(InputElement.PointerWheelChangedEvent, OnThumbnailPointerWheelChanged, RoutingStrategies.Tunnel);
        }
    }

    private void OnThumbnailPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_thumbnailScrollViewer is null)
        {
            return;
        }

        double delta = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) ? e.Delta.X : e.Delta.Y;
        if (Math.Abs(delta) < 0.001)
        {
            return;
        }

        double maxOffsetX = Math.Max(0.0, _thumbnailScrollViewer.Extent.Width - _thumbnailScrollViewer.Viewport.Width);
        double nextX = Math.Clamp(_thumbnailScrollViewer.Offset.X - (delta * ThumbnailWheelStep), 0.0, maxOffsetX);
        _thumbnailScrollViewer.Offset = new Vector(nextX, 0.0);
        e.Handled = true;
    }

    private void OnThumbnailContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (_viewModel is not null && e.Container.DataContext is ReaderThumbnailItemViewModel item)
        {
            _viewModel.NotifyThumbnailContainerPrepared(item);
        }
    }

    private void OnThumbnailContainerClearing(object? sender, ContainerClearingEventArgs e)
    {
        if (_viewModel is not null && e.Container.DataContext is ReaderThumbnailItemViewModel item)
        {
            _viewModel.NotifyThumbnailContainerClearing(item);
        }
    }

    private void OnThumbnailScrollToPageRequested(object? sender, int pageIndex)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_isAttached || _viewModel is null || pageIndex < 0 || pageIndex >= _viewModel.Thumbnails.Count)
            {
                return;
            }

            PART_ThumbnailListBox.ScrollIntoView(_viewModel.Thumbnails[pageIndex]);
        }, DispatcherPriority.Loaded);
    }

    private void FocusReaderCanvasDeferred()
    {
        Dispatcher.UIThread.Post(
            () =>
            {
                if (_isAttached)
                {
                    PART_ReaderCanvas.Focus();
                }
            },
            DispatcherPriority.Input);
    }

    private void OnReaderKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        // Allow ComboBox / popup navigation while settings popover is open, except Esc.
        if (_viewModel.IsSettingsOpen && e.Key != Key.Escape)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Left:
            case Key.A:
                _viewModel.HandleLeftZoneClick();
                e.Handled = true;
                break;

            case Key.Right:
            case Key.D:
                _viewModel.HandleRightZoneClick();
                e.Handled = true;
                break;

            case Key.Down:
            case Key.S:
                if (_viewModel.ReadingMode == ReadingMode.Webtoon)
                {
                    PART_ReaderCanvas.ScrollWebtoonBy(WebtoonKeyScrollStep);
                }
                else
                {
                    _viewModel.NextPageCommand.Execute(null);
                }

                e.Handled = true;
                break;

            case Key.Up:
            case Key.W:
                if (_viewModel.ReadingMode == ReadingMode.Webtoon)
                {
                    PART_ReaderCanvas.ScrollWebtoonBy(-WebtoonKeyScrollStep);
                }
                else
                {
                    _viewModel.PreviousPageCommand.Execute(null);
                }

                e.Handled = true;
                break;

            case Key.Space:
            case Key.PageDown:
                if (_viewModel.ReadingMode == ReadingMode.Webtoon)
                {
                    PART_ReaderCanvas.ScrollWebtoonBy(Math.Max(WebtoonKeyScrollStep, Bounds.Height * 0.78));
                }
                else
                {
                    _viewModel.NextPageCommand.Execute(null);
                }

                e.Handled = true;
                break;

            case Key.PageUp:
                if (_viewModel.ReadingMode == ReadingMode.Webtoon)
                {
                    PART_ReaderCanvas.ScrollWebtoonBy(-Math.Max(WebtoonKeyScrollStep, Bounds.Height * 0.78));
                }
                else
                {
                    _viewModel.PreviousPageCommand.Execute(null);
                }

                e.Handled = true;
                break;

            case Key.Home:
                _viewModel.FirstPageCommand.Execute(null);
                e.Handled = true;
                break;

            case Key.End:
                _viewModel.LastPageCommand.Execute(null);
                e.Handled = true;
                break;

            case Key.H:
                _viewModel.ToggleHudCommand.Execute(null);
                e.Handled = true;
                break;

            case Key.T:
                _viewModel.ToggleThumbnailStripCommand.Execute(null);
                e.Handled = true;
                break;

            case Key.F:
            case Key.F11:
                _viewModel.ToggleFullscreenCommand.Execute(null);
                e.Handled = true;
                break;

            case Key.OemPlus:
            case Key.Add:
                _viewModel.ZoomInCommand.Execute(null);
                e.Handled = true;
                break;

            case Key.OemMinus:
            case Key.Subtract:
                _viewModel.ZoomOutCommand.Execute(null);
                e.Handled = true;
                break;

            case Key.D0:
            case Key.NumPad0:
                _viewModel.ResetZoomCommand.Execute(null);
                e.Handled = true;
                break;

            case Key.Escape:
                if (_viewModel.IsAnyTopMenuOpen)
                {
                    _viewModel.CloseTopPopupsCommand.Execute(null);
                }
                else if (_viewModel.IsSettingsOpen)
                {
                    _viewModel.CloseSettingsCommand.Execute(null);
                }
                else if (_viewModel.IsThumbnailStripOpen)
                {
                    _viewModel.CloseThumbnailStripCommand.Execute(null);
                }
                else if (_viewModel.IsFullscreen)
                {
                    _viewModel.ToggleFullscreenCommand.Execute(null);
                }
                else if (_viewModel.IsShowingInterstitial)
                {
                    _viewModel.DismissInterstitialCommand.Execute(null);
                }
                else
                {
                    _ = _viewModel.ExitReaderCommand.ExecuteAsync(null);
                }

                e.Handled = true;
                break;
        }
    }
}
