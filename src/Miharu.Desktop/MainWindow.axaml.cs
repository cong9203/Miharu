using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.Services;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop;

public partial class MainWindow : Window
{
    private const double ExpandedLeftMargin = 248.0;
    private const double CollapsedLeftMargin = 88.0;
    private const double SidebarDelta = ExpandedLeftMargin - CollapsedLeftMargin;
    private const double TopCardVisibleMargin = 80.0;
    private const double TopCardHiddenMargin = 12.0;
    private const double TopCardSlideDelta = 48.0;

    private static readonly TimeSpan ShellAnimationDuration = TimeSpan.FromMilliseconds(200);

    private readonly TranslateTransform _bottomCardTranslate = new();

    private MainWindowViewModel? _boundViewModel;
    private WindowState _preFullscreenWindowState = WindowState.Normal;
    private bool _isClosingAfterReaderFlush;
    private bool _lastSidebarCollapsed;
    private bool _lastTopCardVisible = true;
    private CancellationTokenSource? _shellAnimationCts;

    public MainWindow()
    {
        InitializeComponent();
        if (PART_BottomCard is not null)
        {
            PART_BottomCard.RenderTransform = _bottomCardTranslate;
        }

        UpdateWindowStateVisuals();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_boundViewModel is not null)
        {
            _boundViewModel.FullscreenRequested -= OnFullscreenRequested;
            _boundViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _boundViewModel = DataContext as MainWindowViewModel;

        if (_boundViewModel is not null)
        {
            _boundViewModel.FullscreenRequested += OnFullscreenRequested;
            _boundViewModel.PropertyChanged += OnViewModelPropertyChanged;
            _lastSidebarCollapsed = _boundViewModel.IsSidebarCollapsed;
            _lastTopCardVisible = _boundViewModel.IsTopCardVisible;
            _boundViewModel.UpdateSettingsModalBounds(Bounds.Width, Bounds.Height);
            SyncBottomCardMarginImmediate();
        }

        UpdateWindowStateVisuals();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        bool hasWindowOverlay = OverlayLayer.GetOverlayLayer(this) is not null;
        bool hasContentOverlay = PART_RootShell is not null && OverlayLayer.GetOverlayLayer(PART_RootShell) is not null;
        CrashLogger.LogMessage(
            "INFO",
            "MainWindow.OnOpened",
            $"OverlayLayer status: Window={hasWindowOverlay}, Content={hasContentOverlay}");
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == WindowStateProperty || change.Property == OffScreenMarginProperty)
        {
            UpdateWindowStateVisuals();
        }
        else if (change.Property == BoundsProperty)
        {
            _boundViewModel?.UpdateSettingsModalBounds(Bounds.Width, Bounds.Height);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _boundViewModel is { IsSettingsOpen: true } vm)
        {
            vm.CloseSettingsCommand.Execute(null);
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!_isClosingAfterReaderFlush && _boundViewModel is { HasActiveReader: true } vm)
        {
            e.Cancel = true;
            _isClosingAfterReaderFlush = true;
            _ = FlushReaderAndCloseAsync(vm);
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        CancelShellAnimation();
        GlassSurface.SetTransitionBlurPaused(false);
        ResponsiveAutoFitPanel.SetGlobalLayoutDeferred(false);

        if (_boundViewModel is not null)
        {
            _boundViewModel.FullscreenRequested -= OnFullscreenRequested;
            _boundViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _boundViewModel = null;
        }

        base.OnClosed(e);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_boundViewModel is null)
        {
            return;
        }

        if (string.Equals(e.PropertyName, nameof(MainWindowViewModel.IsSidebarCollapsed), StringComparison.Ordinal))
        {
            bool collapsed = _boundViewModel.IsSidebarCollapsed;
            if (collapsed != _lastSidebarCollapsed)
            {
                _lastSidebarCollapsed = collapsed;
                _ = AnimateSidebarFlipAsync(collapsed);
            }
        }
        else if (string.Equals(e.PropertyName, nameof(MainWindowViewModel.IsTopCardVisible), StringComparison.Ordinal))
        {
            bool visible = _boundViewModel.IsTopCardVisible;
            if (visible != _lastTopCardVisible)
            {
                _lastTopCardVisible = visible;
                _ = AnimateTopCardFlipAsync(visible);
            }
        }
    }

    private void SyncBottomCardMarginImmediate()
    {
        if (PART_BottomCard is null || _boundViewModel is null)
        {
            return;
        }

        double left = _boundViewModel.IsSidebarCollapsed ? CollapsedLeftMargin : ExpandedLeftMargin;
        double top = _boundViewModel.IsTopCardVisible ? TopCardVisibleMargin : TopCardHiddenMargin;
        PART_BottomCard.Margin = new Thickness(left, top, 12, 12);
        _bottomCardTranslate.X = 0;
        _bottomCardTranslate.Y = 0;
    }

    private async Task AnimateSidebarFlipAsync(bool collapsing)
    {
        if (PART_BottomCard is null || _boundViewModel is null)
        {
            return;
        }

        CancellationToken token = ResetShellAnimationToken();
        double top = _boundViewModel.IsTopCardVisible ? TopCardVisibleMargin : TopCardHiddenMargin;

        GlassSurface.SetTransitionBlurPaused(true);
        try
        {
            if (collapsing)
            {
                // Single layout pass to final wider bounds, then GPU-only slide from old left edge (+160 -> 0).
                PART_BottomCard.Margin = new Thickness(CollapsedLeftMargin, top, 12, 12);
                await RunTranslateAnimationAsync(TranslateTransform.XProperty, SidebarDelta, 0.0, token).ConfigureAwait(true);
            }
            else
            {
                // GPU-only slide right (0 -> +160) with zero per-frame reflow, then single atomic snap to final bounds.
                await RunTranslateAnimationAsync(TranslateTransform.XProperty, 0.0, SidebarDelta, token).ConfigureAwait(true);
                if (!token.IsCancellationRequested)
                {
                    PART_BottomCard.Margin = new Thickness(ExpandedLeftMargin, top, 12, 12);
                    _bottomCardTranslate.X = 0.0;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer transition; SyncBottomCardMarginImmediate runs on final settle.
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                SyncBottomCardMarginImmediate();
                GlassSurface.SetTransitionBlurPaused(false);
            }
        }
    }

    private async Task AnimateTopCardFlipAsync(bool showingTopCard)
    {
        if (PART_BottomCard is null || _boundViewModel is null)
        {
            return;
        }

        CancellationToken token = ResetShellAnimationToken();
        double left = _boundViewModel.IsSidebarCollapsed ? CollapsedLeftMargin : ExpandedLeftMargin;
        double targetTop = showingTopCard ? TopCardVisibleMargin : TopCardHiddenMargin;

        GlassSurface.SetTransitionBlurPaused(true);
        try
        {
            // Single layout pass to target top edge, then GPU-only vertical slide into place.
            PART_BottomCard.Margin = new Thickness(left, targetTop, 12, 12);
            double fromY = showingTopCard ? -TopCardSlideDelta : TopCardSlideDelta;
            await RunTranslateAnimationAsync(TranslateTransform.YProperty, fromY, 0.0, token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer transition.
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                SyncBottomCardMarginImmediate();
                GlassSurface.SetTransitionBlurPaused(false);
            }
        }
    }

    private Task RunTranslateAnimationAsync(
        AvaloniaProperty property,
        double from,
        double to,
        CancellationToken cancellationToken)
    {
        var animation = new Animation
        {
            Duration = ShellAnimationDuration,
            Easing = new CubicEaseOut(),
            FillMode = FillMode.None,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0.0),
                    Setters = { new Setter(property, from) }
                },
                new KeyFrame
                {
                    Cue = new Cue(1.0),
                    Setters = { new Setter(property, to) }
                }
            }
        };

        return animation.RunAsync(_bottomCardTranslate, cancellationToken);
    }

    private CancellationToken ResetShellAnimationToken()
    {
        CancelShellAnimation();
        _shellAnimationCts = new CancellationTokenSource();
        return _shellAnimationCts.Token;
    }

    private void CancelShellAnimation()
    {
        if (_shellAnimationCts is null)
        {
            return;
        }

        _shellAnimationCts.Cancel();
        _shellAnimationCts.Dispose();
        _shellAnimationCts = null;
    }

    private async Task FlushReaderAndCloseAsync(MainWindowViewModel viewModel)
    {
        try
        {
            await viewModel.CloseActiveReaderAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Services.CrashLogger.LogException("MainWindow.FlushReaderAndCloseAsync", ex);
        }
        finally
        {
            Close();
        }
    }

    private void OnFullscreenRequested(object? sender, bool enableFullscreen)
    {
        if (enableFullscreen)
        {
            if (WindowState != WindowState.FullScreen)
            {
                _preFullscreenWindowState = WindowState == WindowState.Maximized
                    ? WindowState.Maximized
                    : WindowState.Normal;
                WindowState = WindowState.FullScreen;
            }
        }
        else if (WindowState == WindowState.FullScreen)
        {
            WindowState = _preFullscreenWindowState;
        }
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeRestoreClick(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void UpdateWindowStateVisuals()
    {
        bool isMaximized = WindowState == WindowState.Maximized;
        bool isFullscreen = WindowState == WindowState.FullScreen;

        if (PART_RootShell is not null)
        {
            PART_RootShell.Margin = isMaximized ? OffScreenMargin : new Thickness(0);
        }

        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.IsMaximized = isMaximized;
            viewModel.SyncFullscreenState(isFullscreen);
        }
    }
}
