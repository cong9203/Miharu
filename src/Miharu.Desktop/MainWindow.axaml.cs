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
        AddHandler(DragDrop.DragEnterEvent, OnWindowDragEnter, RoutingStrategies.Bubble, handledEventsToo: true);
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

        if (_batchMetadataAnimationTimer is not null)
        {
            _batchMetadataAnimationTimer.Stop();
            _batchMetadataAnimationTimer = null;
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
}
