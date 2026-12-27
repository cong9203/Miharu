using System.ComponentModel;
using System.Numerics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.Services;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop;

public partial class MainWindow : Window
{
    private const double ExpandedLeftMargin = 220.0;
    private const double CollapsedLeftMargin = 80.0;
    private const double TopCardVisibleMargin = 72.0;
    private const double TopCardHiddenMargin = 8.0;

    private static readonly TimeSpan ShellAnimationDuration = TimeSpan.FromMilliseconds(280);
    private static readonly TimeSpan TransitionBlurPauseDuration = TimeSpan.FromMilliseconds(310);
    private static readonly TimeSpan StartupUncloakFallbackDuration = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan SettingsOpenDuration = TimeSpan.FromMilliseconds(160);
    private static readonly TimeSpan SettingsCloseDuration = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan SettingsCloseHideDelay = TimeSpan.FromMilliseconds(130);

    private MainWindowViewModel? _boundViewModel;
    private WindowState _preFullscreenWindowState = WindowState.Normal;
    private bool _isClosingAfterReaderFlush;
    private bool _lastSidebarCollapsed;
    private bool _lastTopCardVisible = true;
    private bool _implicitAnimationsAttached;
    private bool _hasUncloakedStartup;
    private int _settingsAnimationGeneration;
    private DispatcherTimer? _transitionBlurPauseTimer;
    private DispatcherTimer? _startupUncloakFallbackTimer;
    private DispatcherTimer? _settingsAnimationTimer;

    public MainWindow()
    {
        InitializeComponent();
        Win32WindowAnimationHelper.Attach(this);
        Win32WindowAnimationHelper.CloakForStartup(this);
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
            UpdateBottomCardMargin();
        }

        UpdateWindowStateVisuals();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        Win32WindowAnimationHelper.EnableNativeAnimations(this);
        ScheduleStartupUncloak();

        bool hasWindowOverlay = OverlayLayer.GetOverlayLayer(this) is not null;
        bool hasContentOverlay = PART_RootShell is not null && OverlayLayer.GetOverlayLayer(PART_RootShell) is not null;
        CrashLogger.LogMessage(
            "INFO",
            "MainWindow.OnOpened",
            $"OverlayLayer status: Window={hasWindowOverlay}, Content={hasContentOverlay}");

        // Attach 120Hz compositor-thread implicit Offset animations after initial layout
        // so startup Frame 1 renders cleanly at its resting position with zero slide-in.
        Dispatcher.UIThread.Post(AttachCompositorImplicitAnimations, DispatcherPriority.Loaded);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == WindowStateProperty || change.Property == OffScreenMarginProperty)
        {
            UpdateWindowStateVisuals();
        }
        else if (change.Property == ActualThemeVariantProperty)
        {
            Win32WindowAnimationHelper.RefreshDwmAttributes(this);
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
        if (_transitionBlurPauseTimer is not null)
        {
            _transitionBlurPauseTimer.Stop();
            _transitionBlurPauseTimer = null;
        }

        if (_startupUncloakFallbackTimer is not null)
        {
            _startupUncloakFallbackTimer.Stop();
            _startupUncloakFallbackTimer = null;
        }

        if (_settingsAnimationTimer is not null)
        {
            _settingsAnimationTimer.Stop();
            _settingsAnimationTimer = null;
        }

        EndShellTransition();
        Win32WindowAnimationHelper.Detach(this);

        if (_boundViewModel is not null)
        {
            _boundViewModel.FullscreenRequested -= OnFullscreenRequested;
            _boundViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _boundViewModel = null;
        }

        base.OnClosed(e);
    }

    private void AttachCompositorImplicitAnimations()
    {
        if (_implicitAnimationsAttached || PART_BottomCard is null)
        {
            return;
        }

        CompositionVisual? bottomVisual = ElementComposition.GetElementVisual(PART_BottomCard);
        if (bottomVisual is null)
        {
            return;
        }

        Compositor compositor = bottomVisual.Compositor;
        var offsetAnimation = compositor.CreateVector3KeyFrameAnimation();
        offsetAnimation.Target = "Offset";
        offsetAnimation.Duration = ShellAnimationDuration;
        offsetAnimation.InsertExpressionKeyFrame(1.0f, "this.FinalValue", new QuinticEaseOut());

        var implicitAnimations = compositor.CreateImplicitAnimationCollection();
        implicitAnimations["Offset"] = offsetAnimation;
        bottomVisual.ImplicitAnimations = implicitAnimations;
        _implicitAnimationsAttached = true;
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
                BeginShellTransition(cacheTopCard: false);
                UpdateBottomCardMargin();
            }
        }
        else if (string.Equals(e.PropertyName, nameof(MainWindowViewModel.IsTopCardVisible), StringComparison.Ordinal))
        {
            bool visible = _boundViewModel.IsTopCardVisible;
            if (visible != _lastTopCardVisible)
            {
                _lastTopCardVisible = visible;
                BeginShellTransition(cacheTopCard: true);
                UpdateBottomCardMargin();
            }
        }
        else if (string.Equals(e.PropertyName, nameof(MainWindowViewModel.IsSettingsOpen), StringComparison.Ordinal))
        {
            AnimateSettingsOverlay(_boundViewModel.IsSettingsOpen);
        }
    }

    private void ScheduleStartupUncloak()
    {
        if (_hasUncloakedStartup)
        {
            return;
        }

        long openedTick = Environment.TickCount64;

        // Safety fallback guarantees the window can never remain stuck cloaked.
        _startupUncloakFallbackTimer = new DispatcherTimer
        {
            Interval = StartupUncloakFallbackDuration
        };
        _startupUncloakFallbackTimer.Tick += (_, _) =>
            CompleteStartupUncloak($"FallbackTimer ({Environment.TickCount64 - openedTick}ms)");
        _startupUncloakFallbackTimer.Start();

        // Wait for two animation frames so Avalonia completes layout and presents the first
        // painted ANGLE/WinUIComposition swapchain frame before DWM reveals the window.
        RequestAnimationFrame(_ =>
        {
            if (_hasUncloakedStartup)
            {
                return;
            }

            RequestAnimationFrame(_ =>
                CompleteStartupUncloak($"RequestAnimationFrame ({Environment.TickCount64 - openedTick}ms)"));
        });
    }

    private void CompleteStartupUncloak(string triggerSource)
    {
        if (_hasUncloakedStartup)
        {
            return;
        }

        _hasUncloakedStartup = true;

        if (_startupUncloakFallbackTimer is not null)
        {
            _startupUncloakFallbackTimer.Stop();
            _startupUncloakFallbackTimer = null;
        }

        Win32WindowAnimationHelper.UncloakAfterFirstFrame(this, triggerSource);
    }

    private void AnimateSettingsOverlay(bool open)
    {
        if (PART_SettingsOverlay is null || PART_SettingsScrim is null || PART_SettingsCard is null)
        {
            return;
        }

        int generation = ++_settingsAnimationGeneration;
        _settingsAnimationTimer?.Stop();

        if (open)
        {
            PART_SettingsOverlay.IsVisible = true;
            PART_SettingsOverlay.IsHitTestVisible = true;

            if (ElementComposition.GetElementVisual(PART_SettingsScrim) is { } preScrim)
            {
                preScrim.Opacity = 0f;
            }

            if (ElementComposition.GetElementVisual(PART_SettingsCard) is { } preCard)
            {
                preCard.Opacity = 0f;
            }

            // Start pure Compositor Opacity + subtle Offset.Y slide on the first render pass
            // after layout arranges the centered modal (zero BitmapCache, zero Scale, 120Hz).
            Dispatcher.UIThread.Post(
                () =>
                {
                    if (_settingsAnimationGeneration != generation || PART_SettingsScrim is null || PART_SettingsCard is null)
                    {
                        return;
                    }

                    CompositionVisual? scrimVisual = ElementComposition.GetElementVisual(PART_SettingsScrim);
                    CompositionVisual? cardVisual = ElementComposition.GetElementVisual(PART_SettingsCard);
                    if (scrimVisual is null || cardVisual is null)
                    {
                        return;
                    }

                    Compositor compositor = cardVisual.Compositor;
                    var easeOut = new CubicEaseOut();

                    var scrimOpacity = compositor.CreateScalarKeyFrameAnimation();
                    scrimOpacity.Duration = SettingsOpenDuration;
                    scrimOpacity.InsertKeyFrame(0f, 0f);
                    scrimOpacity.InsertKeyFrame(1f, 1f, easeOut);
                    scrimVisual.Opacity = 1f;
                    scrimVisual.StartAnimation("Opacity", scrimOpacity);

                    var cardOpacity = compositor.CreateScalarKeyFrameAnimation();
                    cardOpacity.Duration = SettingsOpenDuration;
                    cardOpacity.InsertKeyFrame(0f, 0f);
                    cardOpacity.InsertKeyFrame(1f, 1f, easeOut);
                    cardVisual.Opacity = 1f;
                    cardVisual.StartAnimation("Opacity", cardOpacity);

                    Vector3D restOffset = cardVisual.Offset;
                    var restVec = new Vector3((float)restOffset.X, (float)restOffset.Y, (float)restOffset.Z);
                    var startVec = new Vector3(restVec.X, restVec.Y + 10f, restVec.Z);
                    var cardOffset = compositor.CreateVector3KeyFrameAnimation();
                    cardOffset.Duration = SettingsOpenDuration;
                    cardOffset.InsertKeyFrame(0f, startVec);
                    cardOffset.InsertKeyFrame(1f, restVec, easeOut);
                    cardVisual.StartAnimation("Offset", cardOffset);
                },
                DispatcherPriority.Render);

            return;
        }

        PART_SettingsOverlay.IsHitTestVisible = false;

        CompositionVisual? closeScrimVisual = ElementComposition.GetElementVisual(PART_SettingsScrim);
        CompositionVisual? closeCardVisual = ElementComposition.GetElementVisual(PART_SettingsCard);
        Vector3D? restoreOffset = null;

        if (closeScrimVisual is not null && closeCardVisual is not null)
        {
            Compositor compositor = closeCardVisual.Compositor;
            var easeIn = new CubicEaseIn();

            var scrimFadeOut = compositor.CreateScalarKeyFrameAnimation();
            scrimFadeOut.Duration = SettingsCloseDuration;
            scrimFadeOut.InsertKeyFrame(0f, closeScrimVisual.Opacity);
            scrimFadeOut.InsertKeyFrame(1f, 0f, easeIn);
            closeScrimVisual.Opacity = 0f;
            closeScrimVisual.StartAnimation("Opacity", scrimFadeOut);

            var cardFadeOut = compositor.CreateScalarKeyFrameAnimation();
            cardFadeOut.Duration = SettingsCloseDuration;
            cardFadeOut.InsertKeyFrame(0f, closeCardVisual.Opacity);
            cardFadeOut.InsertKeyFrame(1f, 0f, easeIn);
            closeCardVisual.Opacity = 0f;
            closeCardVisual.StartAnimation("Opacity", cardFadeOut);

            Vector3D currentOffset = closeCardVisual.Offset;
            restoreOffset = currentOffset;
            var currentVec = new Vector3((float)currentOffset.X, (float)currentOffset.Y, (float)currentOffset.Z);
            var endVec = new Vector3(currentVec.X, currentVec.Y + 8f, currentVec.Z);
            var cardSlideOut = compositor.CreateVector3KeyFrameAnimation();
            cardSlideOut.Duration = SettingsCloseDuration;
            cardSlideOut.InsertKeyFrame(0f, currentVec);
            cardSlideOut.InsertKeyFrame(1f, endVec, easeIn);
            closeCardVisual.StartAnimation("Offset", cardSlideOut);
        }

        _settingsAnimationTimer = new DispatcherTimer
        {
            Interval = SettingsCloseHideDelay
        };
        _settingsAnimationTimer.Tick += (_, _) =>
        {
            _settingsAnimationTimer?.Stop();
            if (_settingsAnimationGeneration != generation)
            {
                return;
            }

            if (restoreOffset is { } offset && PART_SettingsCard is not null && ElementComposition.GetElementVisual(PART_SettingsCard) is { } v)
            {
                v.Offset = offset;
            }

            if (PART_SettingsOverlay is not null)
            {
                PART_SettingsOverlay.IsVisible = false;
            }
        };
        _settingsAnimationTimer.Start();
    }

    private void UpdateBottomCardMargin()
    {
        if (PART_BottomCard is null || _boundViewModel is null)
        {
            return;
        }

        double left = _boundViewModel.IsSidebarCollapsed ? CollapsedLeftMargin : ExpandedLeftMargin;
        double top = _boundViewModel.IsTopCardVisible ? TopCardVisibleMargin : TopCardHiddenMargin;
        PART_BottomCard.Margin = new Thickness(left, top, 8, 8);
    }

    private void BeginShellTransition(bool cacheTopCard)
    {
        // Defer 50+ card grid re-measures BEFORE the margin updates, pause live header blur,
        // and promote the sliding card(s) to GPU BitmapCache textures so every 120Hz frame is a
        // single texture blit instead of re-rasterizing 20+ card shadows and a 36px GlassPanel shadow.
        ResponsiveAutoFitPanel.SetGlobalLayoutDeferred(true);
        GlassSurface.SetTransitionBlurPaused(true);

        if (PART_BottomCard is not null && PART_BottomCard.CacheMode is null)
        {
            PART_BottomCard.CacheMode = new BitmapCache();
        }

        if (cacheTopCard && PART_TopCard is not null && PART_TopCard.CacheMode is null)
        {
            PART_TopCard.CacheMode = new BitmapCache();
        }

        if (_transitionBlurPauseTimer is null)
        {
            _transitionBlurPauseTimer = new DispatcherTimer
            {
                Interval = TransitionBlurPauseDuration
            };
            _transitionBlurPauseTimer.Tick += (_, _) =>
            {
                _transitionBlurPauseTimer?.Stop();
                EndShellTransition();
            };
        }
        else
        {
            _transitionBlurPauseTimer.Stop();
        }

        _transitionBlurPauseTimer.Start();
    }

    private void EndShellTransition()
    {
        if (PART_BottomCard is not null)
        {
            PART_BottomCard.CacheMode = null;
        }

        if (PART_TopCard is not null)
        {
            PART_TopCard.CacheMode = null;
        }

        GlassSurface.SetTransitionBlurPaused(false);
        ResponsiveAutoFitPanel.SetGlobalLayoutDeferred(false);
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
        Win32WindowAnimationHelper.Minimize(this);
    }

    private void OnMaximizeRestoreClick(object? sender, RoutedEventArgs e)
    {
        Win32WindowAnimationHelper.ToggleMaximizeRestore(this);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnPixivSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _boundViewModel is not null)
        {
            _boundViewModel.SubmitPixivSearch();
            e.Handled = true;
        }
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

        Win32WindowAnimationHelper.RefreshDwmAttributes(this);
    }
}
