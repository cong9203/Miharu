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
    partial void OnIsStorageBusyChanged(bool value)
    {
        ClearCoverCacheCommand.NotifyCanExecuteChanged();
        ExportBackupCommand.NotifyCanExecuteChanged();
        RestoreBackupCommand.NotifyCanExecuteChanged();
    }

    partial void OnStorageStatusTextChanged(string value) => OnPropertyChanged(nameof(HasStorageStatus));

    // Instant-apply property change handlers
    partial void OnSelectedThemePreferenceChanged(ThemePreference value)
    {
        OnPropertyChanged(nameof(IsAutoThemeSelected));
        OnPropertyChanged(nameof(IsLightThemeSelected));
        OnPropertyChanged(nameof(IsDarkThemeSelected));

        if (_isSyncing)
        {
            return;
        }

        _themeService.SetThemePreference(value);
        _settingsService.Update(s => s with { ThemeMode = value });
    }

    [RelayCommand]
    private void SelectAutoTheme() => SelectedThemePreference = ThemePreference.System;

    [RelayCommand]
    private void SelectLightTheme() => SelectedThemePreference = ThemePreference.Light;

    [RelayCommand]
    private void SelectDarkTheme() => SelectedThemePreference = ThemePreference.Dark;

    partial void OnIsAdaptiveCoverTintEnabledChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _themeService.SetAdaptiveCoverTintEnabled(value);
        _settingsService.Update(s => s with { IsAdaptiveCoverTintEnabled = value });
    }

    partial void OnIsGlassTransparencyEnabledChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _themeService.SetGlassTransparencyEnabled(value);
        _settingsService.Update(s => s with { IsGlassTransparencyEnabled = value });
    }

    partial void OnIsAmbientTintEnabledChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _themeService.SetAmbientTintEnabled(value);
        _settingsService.Update(s => s with { IsAmbientTintEnabled = value });
    }

    partial void OnStartMaximizedChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { StartMaximized = value });
    }

    partial void OnStartDirectlyInLastReadingChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { StartDirectlyInLastReading = value });
    }

    partial void OnStartInLastReadingLibraryOnlyChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { StartInLastReadingLibraryOnly = value });
    }

    [RelayCommand]
    private void SelectAccent(string hex)
    {
        _themeService.SetGlobalAccent(hex);
        _settingsService.Update(s => s with { AccentHex = _themeService.GlobalAccentHex });
    }

    [RelayCommand(CanExecute = nameof(CanRunStorageAction))]
    private async Task ClearCoverCacheAsync()
    {
        IsStorageBusy = true;
        StorageStatusText = "Clearing cover cache...";
        try
        {
            await _orchestrator
                .ClearCoverCacheAsync(_cachePathProvider.CoverCacheDirectory, _coverLoader)
                .ConfigureAwait(true);
            StorageStatusText = "Cover cache cleared. Covers regenerate automatically on next scan.";
            await RefreshCoverCacheSizeAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.ClearCoverCacheAsync", ex);
            StorageStatusText = $"Failed to clear cover cache: {ex.Message}";
        }
        finally
        {
            IsStorageBusy = false;
        }
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        OpenDirectoryInExplorer(_settingsService.DataDirectoryPath);
    }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        OpenDirectoryInExplorer(CrashLogger.LogsDirectoryPath);
    }

    [RelayCommand(CanExecute = nameof(CanRunStorageAction))]
    private async Task ExportBackupAsync()
    {
        string suggestedName = $"miharu-backup-{DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.db";
        string? destination = await _folderPicker.PickSaveFileAsync(
            title: "Export Database Backup",
            suggestedFileName: suggestedName,
            defaultExtension: "db",
            filterName: "SQLite Database",
            patterns: ["*.db"]).ConfigureAwait(true);

        if (string.IsNullOrWhiteSpace(destination))
        {
            return;
        }

        IsStorageBusy = true;
        StorageStatusText = "Exporting database backup...";
        try
        {
            await _orchestrator.ExportDatabaseBackupAsync(destination).ConfigureAwait(true);
            StorageStatusText = $"Backup exported to {Path.GetFileName(destination)}.";
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.ExportBackupAsync", ex, $"Destination={destination}");
            StorageStatusText = $"Backup export failed: {ex.Message}";
        }
        finally
        {
            IsStorageBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunStorageAction))]
    private async Task RestoreBackupAsync()
    {
        string? sourcePath = await _folderPicker.PickOpenFileAsync(
            title: "Select Database Backup to Restore",
            filterName: "SQLite Database",
            patterns: ["*.db"]).ConfigureAwait(true);

        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return;
        }

        OpenConfirmation(
            title: "Restore Database Backup",
            message: $"Replace your current library database with \"{Path.GetFileName(sourcePath)}\"? Existing library entries and reading progress will be overwritten.",
            confirmLabel: "Restore Backup",
            onConfirm: () => ExecuteRestoreBackupAsync(sourcePath));
    }

    private bool CanRunStorageAction() => !IsStorageBusy;

    [RelayCommand]
    private void RequestResetSettings()
    {
        OpenConfirmation(
            title: "Reset Settings",
            message: "Reset appearance, library, reader, and downloader preferences to defaults? Your library folders, downloaded files, and reading progress will not be affected.",
            confirmLabel: "Reset to Defaults",
            isDestructive: true,
            onConfirm: () =>
            {
                AppSettings defaults = _settingsService.ResetToDefaults();
                _themeService.ApplyAppearance(
                    defaults.ThemeMode,
                    defaults.AccentHex,
                    defaults.IsAdaptiveCoverTintEnabled,
                    defaults.IsGlassTransparencyEnabled,
                    defaults.IsAmbientTintEnabled);
                _downloadQueueService.NotifySettingsChanged();
                RefreshFileAssociationStatus();
                return Task.CompletedTask;
            });
    }

    partial void OnIsFileAssociationsRegisteredChanged(bool value)
    {
        if (_isSyncingFileAssociations)
        {
            return;
        }

        FileAssociationResult result;
        if (value)
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
            {
                FileAssociationStatus current = _fileAssociationService.GetStatus();
                _isSyncingFileAssociations = true;
                IsFileAssociationsRegistered = current.IsRegistered;
                _isSyncingFileAssociations = false;
                FileAssociationStatusText = current.Summary;
                FileAssociationFeedbackText = "Could not locate Miharu.exe to register file associations.";
                IsFileAssociationFeedbackError = true;
                IsFileAssociationFeedbackVisible = true;
                return;
            }

            result = _fileAssociationService.RegisterCurrentUserAssociations(exePath);
        }
        else
        {
            result = _fileAssociationService.UnregisterCurrentUserAssociations();
        }

        _isSyncingFileAssociations = true;
        IsFileAssociationsRegistered = result.Status.IsRegistered;
        _isSyncingFileAssociations = false;
        FileAssociationStatusText = result.Status.Summary;
        FileAssociationFeedbackText = result.Succeeded ? string.Empty : result.Message;
        IsFileAssociationFeedbackError = !result.Succeeded;
        IsFileAssociationFeedbackVisible = !result.Succeeded && !string.IsNullOrWhiteSpace(result.Message);
    }

    private void RefreshFileAssociationStatus()
    {
        FileAssociationStatus status = _fileAssociationService.GetStatus();
        _isSyncingFileAssociations = true;
        IsFileAssociationsRegistered = status.IsRegistered;
        _isSyncingFileAssociations = false;
        FileAssociationStatusText = status.Summary;

        // Surface path-mismatch note inline without mutating registry state.
        bool hasPathMismatch = status.IsSupportedOnPlatform &&
                               !status.IsRegistered &&
                               !string.IsNullOrWhiteSpace(status.RegisteredExecutablePath);
        if (hasPathMismatch)
        {
            FileAssociationFeedbackText = status.Summary;
            IsFileAssociationFeedbackError = false;
            IsFileAssociationFeedbackVisible = true;
        }
        else if (!IsFileAssociationFeedbackError)
        {
            FileAssociationFeedbackText = string.Empty;
            IsFileAssociationFeedbackVisible = false;
        }
    }

    [RelayCommand]
    private void OpenWindowsDefaultApps()
    {
        FileAssociationResult result = _fileAssociationService.OpenDefaultAppsSettings();
        FileAssociationStatusText = result.Status.Summary;
        FileAssociationFeedbackText = result.Succeeded ? string.Empty : result.Message;
        IsFileAssociationFeedbackError = !result.Succeeded;
        IsFileAssociationFeedbackVisible = !result.Succeeded && !string.IsNullOrWhiteSpace(result.Message);
    }

    [RelayCommand]
    private async Task ConfirmDialogAsync()
    {
        Func<Task>? action = _pendingConfirmationAction;
        CloseConfirmation();

        if (action is not null)
        {
            await action().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private void CancelDialog() => CloseConfirmation();

    public async Task RefreshCoverCacheSizeAsync()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            long bytes = await _orchestrator
                .CalculateCoverCacheSizeBytesAsync(_cachePathProvider.CoverCacheDirectory)
                .ConfigureAwait(true);
            if (!_disposed)
            {
                CoverCacheSizeLabel = FormatByteSize(bytes);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.RefreshCoverCacheSizeAsync", ex);
            if (!_disposed)
            {
                CoverCacheSizeLabel = "Unavailable";
            }
        }
    }

    private async Task ExecuteRestoreBackupAsync(string sourcePath)
    {
        IsStorageBusy = true;
        StorageStatusText = "Restoring database backup...";
        try
        {
            await _orchestrator.RestoreDatabaseBackupAsync(sourcePath).ConfigureAwait(true);
            StorageStatusText = "Database restored and library refreshed.";
            DatabaseStatus = "Ready (SQLite WAL mode active)";
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.ExecuteRestoreBackupAsync", ex, $"Source={sourcePath}");
            StorageStatusText = $"Restore failed: {ex.Message}";
        }
        finally
        {
            IsStorageBusy = false;
        }
    }

    private void OpenConfirmation(
        string title,
        string message,
        string confirmLabel,
        Func<Task> onConfirm,
        bool isDestructive = false)
    {
        ConfirmationTitle = title;
        ConfirmationMessage = message;
        ConfirmationConfirmLabel = confirmLabel;
        IsConfirmationDestructive = isDestructive;
        _pendingConfirmationAction = onConfirm;
        IsConfirmationOpen = true;
    }

    private void CloseConfirmation()
    {
        IsConfirmationOpen = false;
        IsConfirmationDestructive = false;
        _pendingConfirmationAction = null;
    }
}
