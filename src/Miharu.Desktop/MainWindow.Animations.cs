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
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.Services;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop;

public partial class MainWindow : Window
{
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

    private void AnimateSettingsOverlay(bool open) =>
        AnimateModalOverlay(
            PART_SettingsOverlay,
            open,
            ref _settingsAnimationGeneration,
            ref _settingsAnimationTimer,
            onCloseCompleted: () => _boundViewModel?.NotifySettingsCloseAnimationCompleted());

    private void AnimateShelfDialogOverlay(bool open) =>
        AnimateModalOverlay(
            PART_ShelfDialogOverlay,
            open,
            ref _shelfAnimationGeneration,
            ref _shelfAnimationTimer);

    private void AnimateBatchEditMetadataOverlay(bool open) =>
        AnimateModalOverlay(
            PART_BatchEditMetadataOverlay,
            open,
            ref _batchMetadataAnimationGeneration,
            ref _batchMetadataAnimationTimer);

    private void AnimateModalOverlay(
        Control? overlay,
        bool open,
        ref int generationField,
        ref DispatcherTimer? timerField,
        Action? onCloseCompleted = null)
    {
        if (overlay is null)
        {
            return;
        }

        int generation = ++generationField;
        timerField?.Stop();

        if (open)
        {
            if (overlay.IsVisible && overlay.Opacity > 0.001)
            {
                overlay.IsHitTestVisible = true;
                overlay.Transitions = SettingsOpenTransitions;
                overlay.Opacity = 1.0;
                return;
            }

            overlay.Transitions = null;
            overlay.Opacity = 0.0;
            overlay.IsHitTestVisible = true;
            overlay.IsVisible = true;

            if (ReferenceEquals(overlay, PART_SettingsOverlay))
            {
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
            else if (ReferenceEquals(overlay, PART_ShelfDialogOverlay))
            {
                RequestAnimationFrame(_ =>
                {
                    if (_shelfAnimationGeneration != generation || PART_ShelfDialogOverlay is null)
                    {
                        return;
                    }

                    PART_ShelfDialogOverlay.Transitions = SettingsOpenTransitions;
                    PART_ShelfDialogOverlay.Opacity = 1.0;
                });
            }
            else
            {
                RequestAnimationFrame(_ =>
                {
                    if (_batchMetadataAnimationGeneration != generation || PART_BatchEditMetadataOverlay is null)
                    {
                        return;
                    }

                    PART_BatchEditMetadataOverlay.Transitions = SettingsOpenTransitions;
                    PART_BatchEditMetadataOverlay.Opacity = 1.0;
                });
            }

            return;
        }

        overlay.IsHitTestVisible = false;
        overlay.Transitions = SettingsCloseTransitions;
        overlay.Opacity = 0.0;

        var timer = new DispatcherTimer
        {
            Interval = SettingsCloseHideDelay
        };
        timerField = timer;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            bool isCurrent = ReferenceEquals(overlay, PART_SettingsOverlay)
                ? _settingsAnimationGeneration == generation
                : ReferenceEquals(overlay, PART_ShelfDialogOverlay)
                    ? _shelfAnimationGeneration == generation
                    : _batchMetadataAnimationGeneration == generation;

            if (!isCurrent)
            {
                return;
            }

            overlay.Transitions = null;
            overlay.Opacity = 0.0;
            overlay.IsVisible = false;
            onCloseCompleted?.Invoke();
        };
        timer.Start();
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
}
