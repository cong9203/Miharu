using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Abstractions;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Downloads;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.MangaDex;
using Miharu.Infrastructure.Pixiv;

namespace Miharu.Desktop.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (CurrentViewMode != settings.BrowseViewMode)
            {
                CurrentViewMode = settings.BrowseViewMode;
            }

            ShowPixivInSidebar = settings.ShowPixivInSidebar;
            ShowMangaDexInSidebar = settings.ShowMangaDexInSidebar;

            // If the user hides whichever online source is currently active, safely navigate back to Library.
            if (!settings.ShowPixivInSidebar && IsPixivGroupActive)
            {
                SelectSection(NavSection.Library);
            }
            else if (!settings.ShowMangaDexInSidebar && IsMangaDexGroupActive)
            {
                SelectSection(NavSection.Library);
            }
        });
    }

    partial void OnIsSettingsOpenChanged(bool value)
    {
        SettingsNavItem.IsSelected = value;
        if (value)
        {
            SettingsSection.IsModalOpen = true;
        }
    }

    public void NotifySettingsCloseAnimationCompleted()
    {
        if (!IsSettingsOpen)
        {
            SettingsSection.IsModalOpen = false;
        }
    }

    partial void OnIsSidebarCollapsedChanged(bool value)
    {
        OnPropertyChanged(nameof(SidebarWidth));
        OnPropertyChanged(nameof(TopCardOuterMargin));

        bool expanded = !value;
        foreach (NavItemViewModel item in PrimaryNavItems)
        {
            item.IsExpanded = expanded;
        }

        foreach (ShelfNavItemViewModel shelf in CustomShelves)
        {
            shelf.IsExpanded = expanded;
        }

        SettingsNavItem.IsExpanded = expanded;
    }

    partial void OnActiveDownloadCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasActiveDownloads));
        OnPropertyChanged(nameof(ActiveDownloadBadgeText));
    }

    partial void OnIsMaximizedChanged(bool value)
    {
        OnPropertyChanged(nameof(MaximizeRestoreIcon));
        OnPropertyChanged(nameof(MaximizeRestoreTooltip));
    }

    /// Updates the centered floating Settings modal dimensions (+15% over v0.3.0: ~80.5% of host bounds,
    /// clamped within comfortable min/max limits <c>760×530</c>–<c>1288×943</c> and host viewport margin).
    /// </summary>
    public void UpdateSettingsModalBounds(double windowWidth, double windowHeight)
    {
        if (!double.IsFinite(windowWidth) || !double.IsFinite(windowHeight) || windowWidth <= 0 || windowHeight <= 0)
        {
            return;
        }

        double maxAvailableWidth = Math.Max(320.0, windowWidth - 48.0);
        double maxAvailableHeight = Math.Max(280.0, windowHeight - 48.0);

        double targetWidth = Math.Clamp(windowWidth * 0.805, 760.0, 1288.0);
        double targetHeight = Math.Clamp(windowHeight * 0.805, 530.0, 943.0);

        SettingsModalWidth = Math.Min(targetWidth, maxAvailableWidth);
        SettingsModalHeight = Math.Min(targetHeight, maxAvailableHeight);
    }

    [RelayCommand]
    private void OpenSettings()
    {
        if (IsInReaderMode)
        {
            return;
        }

        CloseAllToolbarPopups();
        IsSettingsOpen = true;
        Dispatcher.UIThread.Post(SettingsSection.OnActivated, DispatcherPriority.Background);
    }

    [RelayCommand]
    private void CloseSettings()
    {
        if (!IsSettingsOpen)
        {
            return;
        }

        if (SettingsSection.IsConfirmationOpen)
        {
            SettingsSection.CancelDialogCommand.Execute(null);
            return;
        }

        if (SettingsSection.IsLicensesDialogOpen)
        {
            SettingsSection.CloseLicensesDialogCommand.Execute(null);
            return;
        }

        if (SettingsSection.IsReleaseNotesDialogOpen)
        {
            SettingsSection.CloseReleaseNotesDialogCommand.Execute(null);
            return;
        }

        IsSettingsOpen = false;
    }

    private void OnSettingsCloseRequested(object? sender, EventArgs e) => CloseSettings();

    private void CloseTransientOverlays()
    {
        CloseAllToolbarPopups();
        IsSettingsOpen = false;
        if (IsBatchEditMetadataOpen)
        {
            CloseBatchEditMetadata();
        }

        if (IsShelfDialogOpen)
        {
            IsShelfDialogOpen = false;
            ShelfDialogError = null;
        }
    }
}
