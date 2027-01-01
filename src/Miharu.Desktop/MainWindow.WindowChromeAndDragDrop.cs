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
        _boundViewModel?.EndDragSession();
    }

    private void OnWindowDragEnter(object? sender, DragEventArgs e)
    {
        // Always invalidate cached drag classification at the start of any new OS drag session.
        _boundViewModel?.BeginDragSession();
        OnWindowDragOver(sender, e);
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
            bool supported = _boundViewModel.HandleDragOver(
                () => ExtractDragFilePaths(e.DataTransfer),
                () => ExtractDragFallbackText(e.DataTransfer));
            e.DragEffects = supported ? DragDropEffects.Copy : DragDropEffects.None;
        }
        catch
        {
            e.DragEffects = DragDropEffects.None;
            _boundViewModel.EndDragSession();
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
            _boundViewModel.EndDragSession();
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
            IReadOnlyList<string> filePaths = ExtractDragFilePaths(e.DataTransfer);
            _boundViewModel.HandleDrop(filePaths, () => ExtractDragFallbackText(e.DataTransfer));
        }
        catch (Exception ex)
        {
            _boundViewModel.EndDragSession();
            CrashLogger.LogException("MainWindow.OnWindowDrop", ex);
        }

        e.Handled = true;
    }

    private static IReadOnlyList<string> ExtractDragFilePaths(IDataTransfer dataTransfer)
    {
        if (!dataTransfer.Formats.Contains(DataFormat.File))
        {
            return [];
        }

        IStorageItem[]? items = dataTransfer.TryGetFiles();
        if (items is not { Length: > 0 })
        {
            return [];
        }

        var results = new List<string>(items.Length);
        foreach (IStorageItem item in items)
        {
            string? localPath = item.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(localPath))
            {
                results.Add(localPath);
            }
        }

        return results;
    }

    private static string? ExtractDragFallbackText(IDataTransfer dataTransfer) =>
        dataTransfer.Formats.Contains(DataFormat.Text)
            ? dataTransfer.TryGetText()
            : null;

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
