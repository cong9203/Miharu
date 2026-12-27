using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.Services;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _boundViewModel;
    private WindowState _preFullscreenWindowState = WindowState.Normal;
    private bool _isClosingAfterReaderFlush;
    private bool _lastTopCardVisible = true;
    private DispatcherTimer? _shellTransitionTimer;

    public MainWindow()
    {
        InitializeComponent();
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
            _lastTopCardVisible = _boundViewModel.IsTopCardVisible;
            _boundViewModel.UpdateSettingsModalBounds(Bounds.Width, Bounds.Height);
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
        if (_shellTransitionTimer is not null)
        {
            _shellTransitionTimer.Stop();
            _shellTransitionTimer = null;
            GlassSurface.SetTransitionBlurPaused(false);
            ResponsiveAutoFitPanel.SetGlobalLayoutDeferred(false);
        }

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
        if (string.Equals(e.PropertyName, nameof(MainWindowViewModel.IsSidebarCollapsed), StringComparison.Ordinal))
        {
            BeginShellTransitionDeferral();
        }
        else if (string.Equals(e.PropertyName, nameof(MainWindowViewModel.IsTopCardVisible), StringComparison.Ordinal) &&
                 _boundViewModel is not null)
        {
            bool visible = _boundViewModel.IsTopCardVisible;
            if (visible != _lastTopCardVisible)
            {
                _lastTopCardVisible = visible;
                BeginShellTransitionDeferral();
            }
        }
    }

    private void BeginShellTransitionDeferral()
    {
        GlassSurface.SetTransitionBlurPaused(true);
        ResponsiveAutoFitPanel.SetGlobalLayoutDeferred(true);

        if (_shellTransitionTimer is null)
        {
            _shellTransitionTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(230)
            };
            _shellTransitionTimer.Tick += (_, _) =>
            {
                _shellTransitionTimer?.Stop();
                GlassSurface.SetTransitionBlurPaused(false);
                ResponsiveAutoFitPanel.SetGlobalLayoutDeferred(false);
            };
        }
        else
        {
            _shellTransitionTimer.Stop();
        }

        _shellTransitionTimer.Start();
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
