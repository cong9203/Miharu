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
    private static readonly TimeSpan StartupUncloakFallbackDuration = TimeSpan.FromMilliseconds(450);
    private static readonly TimeSpan SettingsOpenDuration = TimeSpan.FromMilliseconds(180);
    private static readonly TimeSpan SettingsOpenCleanupDelay = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan SettingsCloseDuration = TimeSpan.FromMilliseconds(130);
    private static readonly TimeSpan SettingsCloseHideDelay = TimeSpan.FromMilliseconds(145);

    private MainWindowViewModel? _boundViewModel;
    private WindowState _preFullscreenWindowState = WindowState.Normal;
    private bool _isClosingAfterReaderFlush;
    private bool _lastSidebarCollapsed;
    private bool _lastTopCardVisible = true;
    private bool _implicitAnimationsAttached;
    private bool _hasUncloakedStartup;
    private bool _hasPrewarmedSettings;
    private int _settingsAnimationGeneration;
    private Vector3D? _settingsRestOffset;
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

        EndSettingsTransitionCache();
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

        _ = RunStartupUncloakAsync(openedTick);
    }

    private async Task RunStartupUncloakAsync(long openedTick)
    {
        try
        {
            // Wait for Avalonia to finish initial layout and schedule render passes.
            await AwaitAnimationFrameAsync().ConfigureAwait(true);
            if (_hasUncloakedStartup)
            {
                return;
            }

            await AwaitAnimationFrameAsync().ConfigureAwait(true);
            if (_hasUncloakedStartup)
            {
                return;
            }

            if (ElementComposition.GetElementVisual(this) is { } rootVisual)
            {
                // Wait until the serialized scene graph is processed and rendered on the render thread.
                await rootVisual.Compositor.RequestCompositionBatchCommitAsync().Rendered.ConfigureAwait(true);
            }

            if (_hasUncloakedStartup)
            {
                return;
            }

            // Wait one more animation frame so the committed ANGLE/WinUIComposition swapchain
            // frame is latched before DwmFlush() + uncloak reveals the window.
            await AwaitAnimationFrameAsync().ConfigureAwait(true);
            CompleteStartupUncloak($"CompositorCommit ({Environment.TickCount64 - openedTick}ms)");
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindow.RunStartupUncloakAsync", ex);
            CompleteStartupUncloak($"ErrorFallback ({Environment.TickCount64 - openedTick}ms)");
        }
    }

    private Task AwaitAnimationFrameAsync()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        RequestAnimationFrame(_ => tcs.TrySetResult());
        return tcs.Task;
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

        // Pre-warm Settings modal layout off-screen once after startup uncloak completes
        // so the first Settings click glides immediately at 120Hz with zero layout stall.
        Dispatcher.UIThread.Post(
            () => _ = PrewarmSettingsModalAsync(),
            DispatcherPriority.Background);
    }

    private async Task PrewarmSettingsModalAsync()
    {
        if (_hasPrewarmedSettings ||
            _boundViewModel is { IsSettingsOpen: true } ||
            PART_SettingsOverlay is null)
        {
            return;
        }

        _hasPrewarmedSettings = true;

        try
        {
            PART_SettingsOverlay.Opacity = 0.0;
            PART_SettingsOverlay.IsHitTestVisible = false;
            PART_SettingsOverlay.IsVisible = true;
            PART_SettingsOverlay.UpdateLayout();

            if (ElementComposition.GetElementVisual(PART_SettingsOverlay) is { } overlayVisual)
            {
                await overlayVisual.Compositor.RequestCompositionBatchCommitAsync().Rendered.ConfigureAwait(true);
            }
            else
            {
                await AwaitAnimationFrameAsync().ConfigureAwait(true);
            }

            // Only re-hide if the user has not opened Settings during the pre-warm frame.
            if (_boundViewModel is not { IsSettingsOpen: true } && PART_SettingsOverlay is not null)
            {
                PART_SettingsOverlay.IsVisible = false;
                PART_SettingsOverlay.Opacity = 1.0;
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindow.PrewarmSettingsModalAsync", ex);
            if (_boundViewModel is not { IsSettingsOpen: true } && PART_SettingsOverlay is not null)
            {
                PART_SettingsOverlay.IsVisible = false;
                PART_SettingsOverlay.Opacity = 1.0;
            }
        }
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
            _ = OpenSettingsOverlayAsync(generation);
            return;
        }

        CloseSettingsOverlay(generation);
    }

    private async Task OpenSettingsOverlayAsync(int generation)
    {
        if (PART_SettingsOverlay is null || PART_SettingsScrim is null || PART_SettingsCard is null)
        {
            return;
        }

        PART_SettingsOverlay.Opacity = 1.0;
        PART_SettingsOverlay.IsVisible = true;
        PART_SettingsOverlay.IsHitTestVisible = true;

        // Cache the static background shell and Settings card as GPU textures during the
        // short ~180ms transition so the scrim fade never re-rasterizes 30+ artwork cards
        // or live backdrop blur layers on every 120Hz frame.
        BeginSettingsTransitionCache();

        if (ElementComposition.GetElementVisual(PART_SettingsScrim) is { } preScrim)
        {
            preScrim.Opacity = 0f;
        }

        if (ElementComposition.GetElementVisual(PART_SettingsCard) is { } preCard)
        {
            preCard.Opacity = 0f;
            if (_settingsRestOffset is { } savedRest)
            {
                preCard.Offset = savedRest;
            }
        }

        PART_SettingsOverlay.UpdateLayout();

        // Commit the Opacity=0 layout frame before launching the 120Hz open animation
        // so first-time or resized layout work never eats into the transition duration.
        if (ElementComposition.GetElementVisual(PART_SettingsCard) is { } commitVisual)
        {
            await commitVisual.Compositor.RequestCompositionBatchCommitAsync().Rendered.ConfigureAwait(true);
        }

        if (_settingsAnimationGeneration != generation || PART_SettingsScrim is null || PART_SettingsCard is null)
        {
            return;
        }

        CompositionVisual? scrimVisual = ElementComposition.GetElementVisual(PART_SettingsScrim);
        CompositionVisual? cardVisual = ElementComposition.GetElementVisual(PART_SettingsCard);
        if (scrimVisual is null || cardVisual is null)
        {
            EndSettingsTransitionCache();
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

        Vector3D restOffset = _settingsRestOffset ?? cardVisual.Offset;
        _settingsRestOffset = restOffset;
        var restVec = new Vector3((float)restOffset.X, (float)restOffset.Y, (float)restOffset.Z);
        var startVec = new Vector3(restVec.X, restVec.Y + 10f, restVec.Z);
        var cardOffset = compositor.CreateVector3KeyFrameAnimation();
        cardOffset.Duration = SettingsOpenDuration;
        cardOffset.InsertKeyFrame(0f, startVec);
        cardOffset.InsertKeyFrame(1f, restVec, easeOut);
        cardVisual.Offset = restOffset;
        cardVisual.StartAnimation("Offset", cardOffset);

        _settingsAnimationTimer = new DispatcherTimer
        {
            Interval = SettingsOpenCleanupDelay
        };
        _settingsAnimationTimer.Tick += (_, _) =>
        {
            _settingsAnimationTimer?.Stop();
            if (_settingsAnimationGeneration != generation)
            {
                return;
            }

            EndSettingsTransitionCache();
        };
        _settingsAnimationTimer.Start();
    }

    private void CloseSettingsOverlay(int generation)
    {
        if (PART_SettingsOverlay is null || PART_SettingsScrim is null || PART_SettingsCard is null)
        {
            return;
        }

        PART_SettingsOverlay.IsHitTestVisible = false;
        BeginSettingsTransitionCache();

        CompositionVisual? closeScrimVisual = ElementComposition.GetElementVisual(PART_SettingsScrim);
        CompositionVisual? closeCardVisual = ElementComposition.GetElementVisual(PART_SettingsCard);
        Vector3D? restoreOffset = _settingsRestOffset;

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
            restoreOffset ??= currentOffset;
            _settingsRestOffset = restoreOffset;
            var currentVec = new Vector3((float)currentOffset.X, (float)currentOffset.Y, (float)currentOffset.Z);
            var endVec = new Vector3(currentVec.X, currentVec.Y + 8f, currentVec.Z);
            var cardSlideOut = compositor.CreateVector3KeyFrameAnimation();
            cardSlideOut.Duration = SettingsCloseDuration;
            cardSlideOut.InsertKeyFrame(0f, currentVec);
            cardSlideOut.InsertKeyFrame(1f, endVec, easeIn);
            // Persist endVec as the resting Offset during fade-out so the card never snaps back
            // in the milliseconds between animation completion and timer hide.
            closeCardVisual.Offset = new Vector3D(endVec.X, endVec.Y, endVec.Z);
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

            if (PART_SettingsOverlay is not null)
            {
                PART_SettingsOverlay.IsVisible = false;
            }

            if (restoreOffset is { } offset && PART_SettingsCard is not null && ElementComposition.GetElementVisual(PART_SettingsCard) is { } v)
            {
                v.Offset = offset;
                v.Opacity = 1f;
            }

            if (PART_SettingsScrim is not null && ElementComposition.GetElementVisual(PART_SettingsScrim) is { } sv)
            {
                sv.Opacity = 1f;
            }

            _settingsRestOffset = null;
            EndSettingsTransitionCache();
            _boundViewModel?.NotifySettingsCloseAnimationCompleted();
        };
        _settingsAnimationTimer.Start();
    }

    private void BeginSettingsTransitionCache()
    {
        GlassSurface.SetTransitionBlurPaused(true);

        if (PART_NormalShellHost is not null && PART_NormalShellHost.CacheMode is null)
        {
            PART_NormalShellHost.CacheMode = new BitmapCache();
        }

        if (PART_SettingsCard is not null && PART_SettingsCard.CacheMode is null)
        {
            PART_SettingsCard.CacheMode = new BitmapCache();
        }
    }

    private void EndSettingsTransitionCache()
    {
        if (PART_NormalShellHost is not null)
        {
            PART_NormalShellHost.CacheMode = null;
        }

        if (PART_SettingsCard is not null)
        {
            PART_SettingsCard.CacheMode = null;
        }

        // Only unpause blur if no shell width/top-card transition timer is currently running.
        if (_transitionBlurPauseTimer is not { IsEnabled: true })
        {
            GlassSurface.SetTransitionBlurPaused(false);
        }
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
