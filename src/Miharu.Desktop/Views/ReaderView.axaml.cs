using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Miharu.Core.Models;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop.Views;

public partial class ReaderView : UserControl
{
    private const double WebtoonKeyScrollStep = 180.0;
    private const double ThumbnailWheelStep = 110.0;
    private static readonly TimeSpan HudAutoHideDelay = TimeSpan.FromSeconds(2.5);

    private readonly DispatcherTimer _hudHideTimer;
    private ReaderViewModel? _viewModel;
    private ScrollViewer? _thumbnailScrollViewer;
    private bool _isPointerOverHud;
    private bool _isAttached;

    public ReaderView()
    {
        InitializeComponent();

        _hudHideTimer = new DispatcherTimer { Interval = HudAutoHideDelay };
        _hudHideTimer.Tick += OnHudHideTimerTick;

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

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        AttachViewModel(DataContext as ReaderViewModel);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        FocusReaderCanvasDeferred();
        RestartHudTimer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _isAttached = false;
        _hudHideTimer.Stop();
        AttachViewModel(null);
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
        else if (e.PropertyName == nameof(ReaderViewModel.IsHudVisible) ||
                 e.PropertyName == nameof(ReaderViewModel.IsHudAutoHideEnabled))
        {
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
        if (_isPointerOverHud || _viewModel is null || !_viewModel.IsHudAutoHideEnabled || _viewModel.IsSettingsOpen || _viewModel.IsThumbnailStripOpen || _viewModel.IsShowingInterstitial)
        {
            return;
        }

        _viewModel.HideHud();
    }

    private void RestartHudTimer()
    {
        _hudHideTimer.Stop();
        if (_viewModel is null || !_viewModel.IsHudAutoHideEnabled || !_viewModel.IsHudVisible || _viewModel.IsSettingsOpen || _viewModel.IsThumbnailStripOpen || _viewModel.IsShowingInterstitial || _isPointerOverHud)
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
                if (_viewModel.IsSettingsOpen)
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
