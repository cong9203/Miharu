using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Abstractions;
using Miharu.Core.Downloads;
using Miharu.Core.Formatting;
using Miharu.Core.MangaDex;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Reader;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Downloads;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.Persistence;
using Miharu.ReadingEngine.Layout;
using Miharu.ReadingEngine.Session;

namespace Miharu.Desktop.ViewModels;

public sealed partial class SettingsViewModel : SectionViewModelBase, IDisposable
{
    partial void OnHasLibraryRootsChanged(bool value)
    {
        OnPropertyChanged(nameof(HasNoLibraryRoots));
        RefreshLibraryCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsScanningChanged(bool value) => RefreshLibraryCommand.NotifyCanExecuteChanged();

    partial void OnAutoScanOnStartupChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { AutoScanOnStartup = value });
    }

    partial void OnAutoWatchLibraryFoldersChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { AutoWatchLibraryFolders = value });
    }

    partial void OnSyncMetadataToComicInfoXmlChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { SyncMetadataToComicInfoXml = value });
    }

    partial void OnSelectedDefaultSortChanged(LibrarySortOptionItem value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultSort = value.Value });
    }

    partial void OnSelectedDefaultReadingModeChanged(SettingsOptionItem<ReadingMode> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultReadingMode = value.Value });
    }

    partial void OnSelectedDefaultReadingDirectionChanged(SettingsOptionItem<ReadingDirection> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultReadingDirection = value.Value });
    }

    partial void OnDefaultOffsetFirstPageChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultOffsetFirstPage = value });
    }

    partial void OnSelectedDefaultFitModeChanged(SettingsOptionItem<FitMode> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultFitMode = value.Value });
    }

    partial void OnSelectedDefaultReaderBackgroundChanged(SettingsOptionItem<ReaderBackgroundTone> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultReaderBackground = value.Value });
    }

    partial void OnSelectedDefaultChapterTransitionChanged(SettingsOptionItem<ChapterTransitionMode> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultChapterTransition = value.Value });
    }

    partial void OnSelectedDefaultPageTransitionChanged(SettingsOptionItem<PageTransitionMode> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultPageTransition = value.Value });
    }

    partial void OnIsHudAutoHideEnabledChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { IsHudAutoHideEnabled = value });
    }

    partial void OnDefaultAutoCropWhiteMarginsChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { DefaultAutoCropWhiteMargins = value });
    }

    partial void OnStartReadingInFullscreenChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { StartReadingInFullscreen = value });
    }

    partial void OnRamCacheLimitIndexChanged(double value)
    {
        OnPropertyChanged(nameof(RamCacheLimitLabel));

        if (_isSyncing)
        {
            return;
        }

        int idx = Math.Clamp((int)Math.Round(value), 0, AppSettings.SupportedRamCacheLimitsMb.Length - 1);
        int mb = AppSettings.SupportedRamCacheLimitsMb[idx];
        _settingsService.Update(s => s with { ReaderRamCacheLimitMb = mb });
    }

    public void ApplySnapshot(LibrarySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        LibraryRoots.Clear();
        foreach (LibraryRoot root in snapshot.Roots)
        {
            Guid rootId = root.Id;
            LibraryRoots.Add(new LibraryRootItemViewModel(
                root,
                new AsyncRelayCommand(() => RemoveFolderAsync(rootId))));
        }

        HasLibraryRoots = LibraryRoots.Count > 0;
    }

    public void UpdateDatabaseStatus(string status) => DatabaseStatus = status;

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        string? folderPath = await _folderPicker.PickFolderAsync("Select Manga Library Folder").ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return;
        }

        await _orchestrator.AddRootAndScanAsync(folderPath).ConfigureAwait(true);
    }

    [RelayCommand]
    private Task RemoveFolderAsync(Guid rootId) => _orchestrator.RemoveRootAsync(rootId);

    [RelayCommand(CanExecute = nameof(CanRefreshLibrary))]
    private Task RefreshLibraryAsync() => _orchestrator.RescanAllAsync();

    private bool CanRefreshLibrary() => HasLibraryRoots && !IsScanning;
}
