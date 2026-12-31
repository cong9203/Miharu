using System.ComponentModel;
using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Platform.Storage;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Miharu.Core.Models;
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
    private static readonly TimeSpan TransitionBlurPauseDuration = TimeSpan.FromMilliseconds(300);
    private static readonly QuinticEaseOut ShellEasing = new();
    private static readonly TimeSpan StartupUncloakFallbackDuration = TimeSpan.FromMilliseconds(450);
    private static readonly TimeSpan SettingsOpenDuration = TimeSpan.FromMilliseconds(160);
    private static readonly TimeSpan SettingsCloseDuration = TimeSpan.FromMilliseconds(140);
    private static readonly TimeSpan SettingsCloseHideDelay = TimeSpan.FromMilliseconds(155);

    private static readonly Transitions SettingsOpenTransitions =
    [
        new DoubleTransition
        {
            Property = OpacityProperty,
            Duration = SettingsOpenDuration,
            Easing = new CubicEaseOut()
        }
    ];

    private static readonly Transitions SettingsCloseTransitions =
    [
        new DoubleTransition
        {
            Property = OpacityProperty,
            Duration = SettingsCloseDuration,
            Easing = new CubicEaseIn()
        }
    ];

    private static readonly TimeSpan SeriesDetailsOpenDuration = TimeSpan.FromMilliseconds(180);
    private static readonly TimeSpan SeriesDetailsBackDuration = TimeSpan.FromMilliseconds(160);
    private static readonly TransformOperations SeriesDetailsOpenStart = TransformOperations.Parse("translateY(10px)");
    private static readonly TransformOperations SeriesDetailsBackStart = TransformOperations.Parse("translateY(-6px)");
    private static readonly TransformOperations DetailsIdentityTransform = TransformOperations.Parse("translateY(0px)");

    private static readonly Transitions SeriesDetailsOpenTransitions =
    [
        new DoubleTransition { Property = OpacityProperty, Duration = SeriesDetailsOpenDuration, Easing = new CubicEaseOut() },
        new TransformOperationsTransition { Property = RenderTransformProperty, Duration = SeriesDetailsOpenDuration, Easing = new CubicEaseOut() }
    ];

    private static readonly Transitions SeriesDetailsBackTransitions =
    [
        new DoubleTransition { Property = OpacityProperty, Duration = SeriesDetailsBackDuration, Easing = new CubicEaseOut() },
        new TransformOperationsTransition { Property = RenderTransformProperty, Duration = SeriesDetailsBackDuration, Easing = new CubicEaseOut() }
    ];

    private int _detailsTransitionGeneration;
    private int _scheduledDetailsResetGeneration;
    private DispatcherTimer? _detailsTransitionTimer;
    private Control? _animatingDetailsTarget;

    private MainWindowViewModel? _boundViewModel;
    private WindowState _preFullscreenWindowState = WindowState.Normal;
    private bool _isClosingAfterReaderFlush;
    private bool _lastSidebarCollapsed;
    private bool _lastTopCardVisible = true;
    private bool _isShellTransitionActive;
    private long _shellTransitionStartTimestamp;
    private Vector3 _shellTransitionFromOffset;
    private Vector3 _shellTransitionToOffset;
    private Vector2 _shellTransitionFromSize;
    private Vector2 _shellTransitionToSize;
    private Size _lastWindowBoundsSize;
    private int _shellTransitionGeneration;
    private int _scheduledShellTransitionGeneration;
    private bool _hasUncloakedStartup;
    private bool _hasPrewarmedSettings;
    private int _settingsAnimationGeneration;
    private int _shelfAnimationGeneration;
    private int _batchMetadataAnimationGeneration;
    private DispatcherTimer? _transitionBlurPauseTimer;
    private DispatcherTimer? _startupUncloakFallbackTimer;
    private DispatcherTimer? _settingsAnimationTimer;
    private DispatcherTimer? _shelfAnimationTimer;
    private DispatcherTimer? _batchMetadataAnimationTimer;

    public MainWindow()
    {
        InitializeComponent();
        FocusDismissHelper.Attach(this);
        AddHandler(InputElement.PointerPressedEvent, OnFilterPopupLightDismissPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(DragDrop.DragEnterEvent, OnWindowDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DragOverEvent, OnWindowDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DragLeaveEvent, OnWindowDragLeave, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DropEvent, OnWindowDrop, RoutingStrategies.Bubble, handledEventsToo: true);
        Deactivated += OnWindowDeactivated;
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

        _lastWindowBoundsSize = Bounds.Size;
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
            Size nextSize = Bounds.Size;
            if (_lastWindowBoundsSize.Width > 0 && _lastWindowBoundsSize.Height > 0 &&
                (Math.Abs(nextSize.Width - _lastWindowBoundsSize.Width) > 0.5 ||
                 Math.Abs(nextSize.Height - _lastWindowBoundsSize.Height) > 0.5))
            {
                CancelShellTransitionAnimations();
            }

            _lastWindowBoundsSize = nextSize;
            _boundViewModel?.UpdateSettingsModalBounds(nextSize.Width, nextSize.Height);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // Strict top-down Esc priority for MangaDex Detail overlays (preview lightbox before Covers modal).
        if (e.Key == Key.Escape && _boundViewModel is { IsViewingMangaDexDetail: true, ActiveMangaDexDetail: { } mdDetail })
        {
            if (mdDetail.IsCoverPreviewOpen)
            {
                mdDetail.CloseCoverPreviewCommand.Execute(null);
                e.Handled = true;
                return;
            }

            if (mdDetail.IsCoversModalOpen)
            {
                mdDetail.CloseCoversModalCommand.Execute(null);
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.Escape && _boundViewModel is { IsBatchEditMetadataOpen: true } batchVm)
        {
            batchVm.CloseBatchEditMetadataCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && _boundViewModel is { IsShelfDialogOpen: true } shelfVm)
        {
            shelfVm.CancelShelfDialogCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && _boundViewModel is { IsDownloaderTabActive: true, DownloaderSection.IsConfirmationOpen: true } dlVm)
        {
            dlVm.DownloaderSection.CancelDialogCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && _boundViewModel is { IsSettingsOpen: true } vm)
        {
            vm.CloseSettingsCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape &&
            _boundViewModel is { } toolbarVm &&
            (toolbarVm.IsFilterPopupOpen || toolbarVm.IsViewPopupOpen || toolbarVm.IsSortPopupOpen))
        {
            toolbarVm.CloseAllToolbarPopups();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && _boundViewModel is { } selVm)
        {
            if (selVm.SelectedSection == NavSection.Library && selVm.LibrarySection.Batch.IsSelectionMode)
            {
                selVm.LibrarySection.Batch.ExitSelectionMode();
                e.Handled = true;
                return;
            }

            if (selVm.SelectedSection == NavSection.Favorites && selVm.FavoritesSection.Batch.IsSelectionMode)
            {
                selVm.FavoritesSection.Batch.ExitSelectionMode();
                e.Handled = true;
                return;
            }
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

        if (_shelfAnimationTimer is not null)
        {
            _shelfAnimationTimer.Stop();
            _shelfAnimationTimer = null;
        }

        EndShellTransition();
        RemoveHandler(InputElement.PointerPressedEvent, OnFilterPopupLightDismissPointerPressed);
        Deactivated -= OnWindowDeactivated;
        FocusDismissHelper.Detach(this);
        Win32WindowAnimationHelper.Detach(this);

        if (_boundViewModel is not null)
        {
            _boundViewModel.FullscreenRequested -= OnFullscreenRequested;
            _boundViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _boundViewModel = null;
        }

        _detailsTransitionTimer?.Stop();
        _detailsTransitionTimer = null;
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
                BeginShellTransition(cacheTopCard: false, reflowGrid: true);
            }
        }
        else if (string.Equals(e.PropertyName, nameof(MainWindowViewModel.IsTopCardVisible), StringComparison.Ordinal))
        {
            bool visible = _boundViewModel.IsTopCardVisible;
            if (visible != _lastTopCardVisible)
            {
                _lastTopCardVisible = visible;
                BeginShellTransition(cacheTopCard: true, reflowGrid: false);
            }
        }
        else if (string.Equals(e.PropertyName, nameof(MainWindowViewModel.IsViewingSeriesDetails), StringComparison.Ordinal))
        {
            if (_boundViewModel.IsViewingSeriesDetails && PART_SeriesDetailsHost is not null)
            {
                AnimateHostEntrance(PART_SeriesDetailsHost, SeriesDetailsOpenStart, SeriesDetailsOpenTransitions, SeriesDetailsOpenDuration);
            }
            else if (!_boundViewModel.IsViewingSeriesDetails && !_boundViewModel.IsInReaderMode)
            {
                Control? returningHost = _boundViewModel.IsFavoritesTabActive
                    ? PART_FavoritesHost
                    : _boundViewModel.IsContinueReadingTabActive
                        ? PART_ContinueReadingHost
                        : _boundViewModel.IsLibraryTabActive
                            ? PART_LibraryHost
                            : null;

                if (returningHost is not null)
                {
                    AnimateHostEntrance(returningHost, SeriesDetailsBackStart, SeriesDetailsBackTransitions, SeriesDetailsBackDuration);
                }
            }
        }
        else if (string.Equals(e.PropertyName, nameof(MainWindowViewModel.IsSettingsOpen), StringComparison.Ordinal))
        {
            AnimateSettingsOverlay(_boundViewModel.IsSettingsOpen);
        }
        else if (string.Equals(e.PropertyName, nameof(MainWindowViewModel.IsShelfDialogOpen), StringComparison.Ordinal))
        {
            bool open = _boundViewModel.IsShelfDialogOpen;
            AnimateShelfDialogOverlay(open);

            if (open)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (PART_ShelfNameTextBox is not null)
                    {
                        PART_ShelfNameTextBox.Focus();
                        PART_ShelfNameTextBox.SelectAll();
                    }
                }, DispatcherPriority.Input);
            }
        }
        else if (string.Equals(e.PropertyName, nameof(MainWindowViewModel.IsBatchEditMetadataOpen), StringComparison.Ordinal))
        {
            AnimateBatchEditMetadataOverlay(_boundViewModel.IsBatchEditMetadataOpen);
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
            PART_SettingsOverlay.Transitions = null;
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
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindow.PrewarmSettingsModalAsync", ex);
            if (_boundViewModel is not { IsSettingsOpen: true } && PART_SettingsOverlay is not null)
            {
                PART_SettingsOverlay.IsVisible = false;
            }
        }
    }

    private void AnimateSettingsOverlay(bool open)
    {
        if (PART_SettingsOverlay is null)
        {
            return;
        }

        int generation = ++_settingsAnimationGeneration;
        _settingsAnimationTimer?.Stop();

        if (open)
        {
            OpenSettingsOverlay(generation);
            return;
        }

        CloseSettingsOverlay(generation);
    }

    private void OpenSettingsOverlay(int generation)
    {
        if (PART_SettingsOverlay is null)
        {
            return;
        }

        // If already visible and mid-fade (reopened during close), smoothly reverse Opacity back to 1.0.
        if (PART_SettingsOverlay.IsVisible && PART_SettingsOverlay.Opacity > 0.001)
        {
            PART_SettingsOverlay.IsHitTestVisible = true;
            PART_SettingsOverlay.Transitions = SettingsOpenTransitions;
            PART_SettingsOverlay.Opacity = 1.0;
            return;
        }

        // Ensure Frame 0 is guaranteed invisible (Opacity=0 with no transition) before IsVisible=true,
        // then start the UI-synchronized DoubleTransition on the next RequestAnimationFrame tick.
        PART_SettingsOverlay.Transitions = null;
        PART_SettingsOverlay.Opacity = 0.0;
        PART_SettingsOverlay.IsHitTestVisible = true;
        PART_SettingsOverlay.IsVisible = true;

        RequestAnimationFrame(_ =>
        {
            if (_settingsAnimationGeneration != generation || PART_SettingsOverlay is null)
            {
                return;
            }

            PART_SettingsOverlay.Transitions = SettingsOpenTransitions;
            PART_SettingsOverlay.Opacity = 1.0;
        });
    }

    private void CloseSettingsOverlay(int generation)
    {
        if (PART_SettingsOverlay is null)
        {
            return;
        }

        PART_SettingsOverlay.IsHitTestVisible = false;
        PART_SettingsOverlay.Transitions = SettingsCloseTransitions;
        PART_SettingsOverlay.Opacity = 0.0;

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
                PART_SettingsOverlay.Transitions = null;
                PART_SettingsOverlay.Opacity = 0.0;
                PART_SettingsOverlay.IsVisible = false;
            }

            _boundViewModel?.NotifySettingsCloseAnimationCompleted();
        };
        _settingsAnimationTimer.Start();
    }

    private void AnimateShelfDialogOverlay(bool open)
    {
        if (PART_ShelfDialogOverlay is null)
        {
            return;
        }

        int generation = ++_shelfAnimationGeneration;
        _shelfAnimationTimer?.Stop();

        if (open)
        {
            if (PART_ShelfDialogOverlay.IsVisible && PART_ShelfDialogOverlay.Opacity > 0.001)
            {
                PART_ShelfDialogOverlay.IsHitTestVisible = true;
                PART_ShelfDialogOverlay.Transitions = SettingsOpenTransitions;
                PART_ShelfDialogOverlay.Opacity = 1.0;
                return;
            }

            PART_ShelfDialogOverlay.Transitions = null;
            PART_ShelfDialogOverlay.Opacity = 0.0;
            PART_ShelfDialogOverlay.IsHitTestVisible = true;
            PART_ShelfDialogOverlay.IsVisible = true;

            RequestAnimationFrame(_ =>
            {
                if (_shelfAnimationGeneration != generation || PART_ShelfDialogOverlay is null)
                {
                    return;
                }

                PART_ShelfDialogOverlay.Transitions = SettingsOpenTransitions;
                PART_ShelfDialogOverlay.Opacity = 1.0;
            });
            return;
        }

        PART_ShelfDialogOverlay.IsHitTestVisible = false;
        PART_ShelfDialogOverlay.Transitions = SettingsCloseTransitions;
        PART_ShelfDialogOverlay.Opacity = 0.0;

        _shelfAnimationTimer = new DispatcherTimer
        {
            Interval = SettingsCloseHideDelay
        };
        _shelfAnimationTimer.Tick += (_, _) =>
        {
            _shelfAnimationTimer?.Stop();
            if (_shelfAnimationGeneration != generation)
            {
                return;
            }

            if (PART_ShelfDialogOverlay is not null)
            {
                PART_ShelfDialogOverlay.Transitions = null;
                PART_ShelfDialogOverlay.Opacity = 0.0;
                PART_ShelfDialogOverlay.IsVisible = false;
            }
        };
        _shelfAnimationTimer.Start();
    }

    private void AnimateBatchEditMetadataOverlay(bool open)
    {
        if (PART_BatchEditMetadataOverlay is null)
        {
            return;
        }

        int generation = ++_batchMetadataAnimationGeneration;
        _batchMetadataAnimationTimer?.Stop();

        if (open)
        {
            if (PART_BatchEditMetadataOverlay.IsVisible && PART_BatchEditMetadataOverlay.Opacity > 0.001)
            {
                PART_BatchEditMetadataOverlay.IsHitTestVisible = true;
                PART_BatchEditMetadataOverlay.Transitions = SettingsOpenTransitions;
                PART_BatchEditMetadataOverlay.Opacity = 1.0;
                return;
            }

            PART_BatchEditMetadataOverlay.Transitions = null;
            PART_BatchEditMetadataOverlay.Opacity = 0.0;
            PART_BatchEditMetadataOverlay.IsHitTestVisible = true;
            PART_BatchEditMetadataOverlay.IsVisible = true;

            RequestAnimationFrame(_ =>
            {
                if (_batchMetadataAnimationGeneration != generation || PART_BatchEditMetadataOverlay is null)
                {
                    return;
                }

                PART_BatchEditMetadataOverlay.Transitions = SettingsOpenTransitions;
                PART_BatchEditMetadataOverlay.Opacity = 1.0;
            });
            return;
        }

        PART_BatchEditMetadataOverlay.IsHitTestVisible = false;
        PART_BatchEditMetadataOverlay.Transitions = SettingsCloseTransitions;
        PART_BatchEditMetadataOverlay.Opacity = 0.0;

        _batchMetadataAnimationTimer = new DispatcherTimer
        {
            Interval = SettingsCloseHideDelay
        };
        _batchMetadataAnimationTimer.Tick += (_, _) =>
        {
            _batchMetadataAnimationTimer?.Stop();
            if (_batchMetadataAnimationGeneration != generation)
            {
                return;
            }

            if (PART_BatchEditMetadataOverlay is not null)
            {
                PART_BatchEditMetadataOverlay.Transitions = null;
                PART_BatchEditMetadataOverlay.Opacity = 0.0;
                PART_BatchEditMetadataOverlay.IsVisible = false;
            }
        };
        _batchMetadataAnimationTimer.Start();
    }

    private void AnimateHostEntrance(
        Control target,
        TransformOperations startTransform,
        Transitions transitions,
        TimeSpan duration)
    {
        ResetDetailsAnimatingTarget();

        int generation = ++_detailsTransitionGeneration;
        _animatingDetailsTarget = target;

        target.Transitions = null;
        target.Opacity = 0.0;
        target.RenderTransform = startTransform;

        RequestAnimationFrame(_ =>
        {
            if (generation != _detailsTransitionGeneration || _animatingDetailsTarget != target)
            {
                return;
            }

            target.Transitions = transitions;
            target.Opacity = 1.0;
            target.RenderTransform = DetailsIdentityTransform;

            _scheduledDetailsResetGeneration = generation;
            if (_detailsTransitionTimer is null)
            {
                _detailsTransitionTimer = new DispatcherTimer();
                _detailsTransitionTimer.Tick += (_, _) =>
                {
                    _detailsTransitionTimer?.Stop();
                    if (_scheduledDetailsResetGeneration == _detailsTransitionGeneration)
                    {
                        ResetDetailsAnimatingTarget();
                    }
                };
            }
            else
            {
                _detailsTransitionTimer.Stop();
            }

            _detailsTransitionTimer.Interval = duration + TimeSpan.FromMilliseconds(25);
            _detailsTransitionTimer.Start();
        });
    }

    private void ResetDetailsAnimatingTarget()
    {
        _detailsTransitionGeneration++;
        _detailsTransitionTimer?.Stop();

        if (_animatingDetailsTarget is { } target)
        {
            target.Transitions = null;
            target.Opacity = 1.0;
            target.RenderTransform = null;
            _animatingDetailsTarget = null;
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

    private void BeginShellTransition(bool cacheTopCard, bool reflowGrid)
    {
        if (PART_BottomCard is null || _boundViewModel is null)
        {
            UpdateBottomCardMargin();
            return;
        }

        // Snapshot current visual Offset/Size (analytically interpolated if a prior shell
        // transition is still in flight) before changing Margin so rapid double-toggles reverse cleanly.
        Vector3 fromOffset;
        Vector2 fromSize;
        if (_isShellTransitionActive)
        {
            double elapsedMs = Stopwatch.GetElapsedTime(_shellTransitionStartTimestamp).TotalMilliseconds;
            double totalMs = ShellAnimationDuration.TotalMilliseconds;
            float t = (float)ShellEasing.Ease(Math.Clamp(elapsedMs / totalMs, 0.0, 1.0));
            fromOffset = Vector3.Lerp(_shellTransitionFromOffset, _shellTransitionToOffset, t);
            fromSize = Vector2.Lerp(_shellTransitionFromSize, _shellTransitionToSize, t);
        }
        else
        {
            Rect currentBounds = PART_BottomCard.Bounds;
            fromOffset = new Vector3((float)currentBounds.X, (float)currentBounds.Y, 0f);
            fromSize = new Vector2((float)Math.Max(0.0, currentBounds.Width), (float)Math.Max(0.0, currentBounds.Height));
        }

        Size hostSize = PART_NormalShellHost is { Bounds: { Width: > 0, Height: > 0 } hb }
            ? hb.Size
            : Bounds.Size;
        double targetLeft = _boundViewModel.IsSidebarCollapsed ? CollapsedLeftMargin : ExpandedLeftMargin;
        double targetTop = _boundViewModel.IsTopCardVisible ? TopCardVisibleMargin : TopCardHiddenMargin;
        var toOffset = new Vector3((float)targetLeft, (float)targetTop, 0f);
        var toSize = new Vector2(
            (float)Math.Max(0.0, hostSize.Width - targetLeft - 8.0),
            (float)Math.Max(0.0, hostSize.Height - targetTop - 8.0));

        // Pause live blur during shell motion; NEVER freeze PART_BottomCard into a static BitmapCache
        // so cards and clip width animate live in lockstep with the Sidebar on Frame 0.
        GlassSurface.SetTransitionBlurPaused(true);

        if (cacheTopCard && PART_TopCard is not null && PART_TopCard.CacheMode is null)
        {
            PART_TopCard.CacheMode = new BitmapCache();
        }

        // Snapshot visible Grid-mode item rects and ScrollContentPresenter clip width BEFORE Margin changes.
        if (reflowGrid)
        {
            ResponsiveAutoFitPanel.PrepareSyncedReflow(ShellAnimationDuration);
        }

        UpdateBottomCardMargin();

        CompositionVisual? bottomVisual = ElementComposition.GetElementVisual(PART_BottomCard);
        if (bottomVisual is not null && fromSize.X > 0.5f && fromSize.Y > 0.5f && toSize.X > 0.5f && toSize.Y > 0.5f)
        {
            Compositor compositor = bottomVisual.Compositor;
            bottomVisual.StopAnimation("Offset");
            bottomVisual.StopAnimation("Size");

            Vector3KeyFrameAnimation offsetAnim = compositor.CreateVector3KeyFrameAnimation();
            offsetAnim.Duration = ShellAnimationDuration;
            offsetAnim.InsertKeyFrame(0f, fromOffset);
            offsetAnim.InsertKeyFrame(1f, toOffset, ShellEasing);
            bottomVisual.StartAnimation("Offset", offsetAnim);

            Vector2KeyFrameAnimation sizeAnim = compositor.CreateVector2KeyFrameAnimation();
            sizeAnim.Duration = ShellAnimationDuration;
            sizeAnim.InsertKeyFrame(0f, fromSize);
            sizeAnim.InsertKeyFrame(1f, toSize, ShellEasing);
            bottomVisual.StartAnimation("Size", sizeAnim);

            _isShellTransitionActive = true;
            _shellTransitionStartTimestamp = Stopwatch.GetTimestamp();
            _shellTransitionFromOffset = fromOffset;
            _shellTransitionToOffset = toOffset;
            _shellTransitionFromSize = fromSize;
            _shellTransitionToSize = toSize;
        }

        int generation = ++_shellTransitionGeneration;
        _scheduledShellTransitionGeneration = generation;
        if (_transitionBlurPauseTimer is null)
        {
            _transitionBlurPauseTimer = new DispatcherTimer
            {
                Interval = TransitionBlurPauseDuration
            };
            _transitionBlurPauseTimer.Tick += (_, _) =>
            {
                _transitionBlurPauseTimer?.Stop();
                if (_scheduledShellTransitionGeneration == _shellTransitionGeneration)
                {
                    EndShellTransition();
                }
            };
        }
        else
        {
            _transitionBlurPauseTimer.Stop();
        }

        _transitionBlurPauseTimer.Start();
    }

    private void CancelShellTransitionAnimations()
    {
        if (!_isShellTransitionActive && (_transitionBlurPauseTimer is null || !_transitionBlurPauseTimer.IsEnabled))
        {
            return;
        }

        _transitionBlurPauseTimer?.Stop();
        ResponsiveAutoFitPanel.CancelActiveReflowAnimations();
        EndShellTransition();
    }

    private void EndShellTransition()
    {
        _shellTransitionGeneration++;
        _isShellTransitionActive = false;

        if (PART_BottomCard is not null)
        {
            CompositionVisual? bottomVisual = ElementComposition.GetElementVisual(PART_BottomCard);
            bottomVisual?.StopAnimation("Offset");
            bottomVisual?.StopAnimation("Size");
            PART_BottomCard.CacheMode = null;
        }

        if (PART_TopCard is not null)
        {
            PART_TopCard.CacheMode = null;
        }

        GlassSurface.SetTransitionBlurPaused(false);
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

    private void OnMangaDexSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _boundViewModel is not null)
        {
            _boundViewModel.SubmitMangaDexSearch();
            e.Handled = true;
        }
    }

    private void OnShelfNameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _boundViewModel is not null)
        {
            _boundViewModel.SubmitShelfDialogCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        _boundViewModel?.CloseAllToolbarPopups();
        _boundViewModel?.ClearDragPreview();
    }

    private void OnWindowDragOver(object? sender, DragEventArgs e)
    {
        if (_boundViewModel is null)
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        try
        {
            IReadOnlyList<string> rawArgs = ExtractDragRawArguments(e.DataTransfer);
            LaunchBatchClassification classification = LaunchTargetClassifier.ClassifyArguments(rawArgs);
            if (classification.HasAnySupported)
            {
                e.DragEffects = DragDropEffects.Copy;
                _boundViewModel.UpdateDragPreview(classification);
            }
            else
            {
                e.DragEffects = DragDropEffects.None;
                _boundViewModel.ClearDragPreview();
            }
        }
        catch
        {
            e.DragEffects = DragDropEffects.None;
            _boundViewModel.ClearDragPreview();
        }

        e.Handled = true;
    }

    private void OnWindowDragLeave(object? sender, DragEventArgs e)
    {
        if (_boundViewModel is null)
        {
            return;
        }

        Point pos = e.GetPosition(this);
        if (pos.X <= 0 || pos.Y <= 0 || pos.X >= Bounds.Width || pos.Y >= Bounds.Height)
        {
            _boundViewModel.ClearDragPreview();
        }
    }

    private void OnWindowDrop(object? sender, DragEventArgs e)
    {
        if (_boundViewModel is null)
        {
            return;
        }

        try
        {
            IReadOnlyList<string> rawArgs = ExtractDragRawArguments(e.DataTransfer);
            _boundViewModel.ClearDragPreview();
            if (rawArgs.Count > 0)
            {
                _boundViewModel.HandleExternalArguments(rawArgs);
            }
        }
        catch (Exception ex)
        {
            _boundViewModel.ClearDragPreview();
            CrashLogger.LogException("MainWindow.OnWindowDrop", ex);
        }

        e.Handled = true;
    }

    private static IReadOnlyList<string> ExtractDragRawArguments(IDataTransfer dataTransfer)
    {
        var results = new List<string>();

        if (dataTransfer.Formats.Contains(DataFormat.File))
        {
            IStorageItem[]? items = dataTransfer.TryGetFiles();
            if (items is { Length: > 0 })
            {
                foreach (IStorageItem item in items)
                {
                    string? localPath = item.TryGetLocalPath();
                    if (!string.IsNullOrWhiteSpace(localPath))
                    {
                        results.Add(localPath);
                    }
                }
            }
        }

        // Fall back to dropped text (e.g., browser URLs dragged straight from address bar/links)
        // when no supported local comic/PDF/image-folder or .url shortcut targets were found.
        if (results.Count == 0 || !LaunchTargetClassifier.ClassifyArguments(results).HasAnySupported)
        {
            if (dataTransfer.Formats.Contains(DataFormat.Text))
            {
                string? text = dataTransfer.TryGetText();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    results.Clear();
                    results.Add(text);
                }
            }
        }

        return results;
    }

    private void OnFilterPopupLightDismissPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_boundViewModel is not { IsFilterPopupOpen: true })
        {
            return;
        }

        Visual? hit = e.Source as Visual;
        if (IsDescendantOf(hit, PART_FilterButton) || IsDescendantOf(hit, PART_FilterPopup?.Child))
        {
            return;
        }

        // Preserve open nested ComboBox dropdown interactions inside the Filter popup.
        Visual? current = hit;
        while (current is not null)
        {
            if (current is PopupRoot or OverlayPopupHost or ComboBoxItem)
            {
                return;
            }

            current = current.GetVisualParent();
        }

        _boundViewModel.IsFilterPopupOpen = false;
    }

    private static bool IsDescendantOf(Visual? candidate, Visual? ancestor)
    {
        if (candidate is null || ancestor is null)
        {
            return false;
        }

        Visual? current = candidate;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            current = current.GetVisualParent();
        }

        return false;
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
