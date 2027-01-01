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
    partial void OnIsCheckingUpdatesChanged(bool value)
    {
        CheckForUpdatesCommand.NotifyCanExecuteChanged();
    }

    partial void OnUpdateCheckPhaseChanged(UpdateCheckButtonPhase value)
    {
        OnPropertyChanged(nameof(IsUpdateButtonIdle));
        OnPropertyChanged(nameof(IsUpdateButtonChecking));
        OnPropertyChanged(nameof(IsUpdateButtonUpToDate));
        OnPropertyChanged(nameof(IsUpdateButtonDevBuild));
        OnPropertyChanged(nameof(IsUpdateButtonFailed));
        OnPropertyChanged(nameof(IsUpdateButtonSuccessState));
        OnPropertyChanged(nameof(IsUpdateButtonErrorState));
    }

    partial void OnIsDownloadingUpdateChanged(bool value)
    {
        NotifyUpdateButtonStates();
    }

    partial void OnIsUpdateDownloadedChanged(bool value)
    {
        NotifyUpdateButtonStates();
    }

    partial void OnHasPendingUpdateChanged(bool value)
    {
        NotifyUpdateButtonStates();
    }

    partial void OnPendingUpdateVersionChanged(string? value)
    {
        OnPropertyChanged(nameof(UpdateBannerHeadline));
    }

    partial void OnUpdateDownloadErrorTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasUpdateDownloadError));
    }

    partial void OnIsLoadingReleaseNotesChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowReleaseNotesFallback));
    }

    partial void OnReleaseNotesFallbackMessageChanged(string value)
    {
        OnPropertyChanged(nameof(ShowReleaseNotesFallback));
    }

    private void NotifyUpdateButtonStates()
    {
        OnPropertyChanged(nameof(ShowCheckForUpdatesButton));
        OnPropertyChanged(nameof(ShowUpdateAvailableBanner));
        OnPropertyChanged(nameof(ShowDownloadUpdateButton));
        OnPropertyChanged(nameof(ShowDownloadingUpdateButton));
        OnPropertyChanged(nameof(ShowInstallUpdateButton));
        OnPropertyChanged(nameof(CanDownloadUpdate));
        OnPropertyChanged(nameof(CanInstallUpdate));
        CheckForUpdatesCommand.NotifyCanExecuteChanged();
        DownloadUpdateCommand.NotifyCanExecuteChanged();
        InstallUpdateCommand.NotifyCanExecuteChanged();
    }

    partial void OnAutoCheckUpdatesOnStartupChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { AutoCheckUpdatesOnStartup = value });
    }

    public void ApplyStartupUpdateCheckResult(UpdateCheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        UpdateDownloadErrorText = string.Empty;
        PendingUpdateVersion = result.IsUpdateAvailable ? result.TargetVersion : null;
        PendingUpdateNotesMarkdown = result.IsUpdateAvailable ? result.ReleaseNotesMarkdown : null;
        HasPendingUpdate = result.IsUpdateAvailable;
        UpdateStatusText = result.StatusMessage;
        UpdateCheckTooltip = string.IsNullOrWhiteSpace(result.StatusMessage)
            ? "Check GitHub Releases for updates"
            : result.StatusMessage;
        if (result.IsUpdateAvailable)
        {
            CancelUpdatePhaseResetTimer();
            UpdateCheckPhase = UpdateCheckButtonPhase.Idle;
        }
    }

    [RelayCommand(CanExecute = nameof(CanCheckForUpdates))]
    private async Task CheckForUpdatesAsync()
    {
        CancelUpdatePhaseResetTimer();
        IsCheckingUpdates = true;
        IsUpdateDownloaded = false;
        UpdateDownloadProgress = 0.0;
        UpdateDownloadPercentText = "0%";
        UpdateDownloadErrorText = string.Empty;
        UpdateStatusText = "Checking for updates...";
        UpdateCheckPhase = UpdateCheckButtonPhase.Checking;
        UpdateCheckTooltip = "Checking GitHub Releases for updates...";
        try
        {
            UpdateCheckResult result = await _updateService.CheckForUpdatesAsync().ConfigureAwait(true);
            PendingUpdateVersion = result.IsUpdateAvailable ? result.TargetVersion : null;
            PendingUpdateNotesMarkdown = result.IsUpdateAvailable ? result.ReleaseNotesMarkdown : null;
            HasPendingUpdate = result.IsUpdateAvailable;
            UpdateStatusText = result.StatusMessage;
            UpdateCheckTooltip = string.IsNullOrWhiteSpace(result.StatusMessage)
                ? "Check GitHub Releases for updates"
                : result.StatusMessage;

            if (result.IsUpdateAvailable)
            {
                UpdateCheckPhase = UpdateCheckButtonPhase.Idle;
            }
            else
            {
                UpdateCheckPhase = result.Outcome switch
                {
                    UpdateCheckOutcome.UpToDate => UpdateCheckButtonPhase.UpToDate,
                    UpdateCheckOutcome.DevBuild => UpdateCheckButtonPhase.DevBuild,
                    UpdateCheckOutcome.Failed => UpdateCheckButtonPhase.Failed,
                    _ => UpdateCheckButtonPhase.Idle
                };
                ScheduleUpdatePhaseReset();
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.CheckForUpdatesAsync", ex);
            string message = AppUpdateService.FormatUpdateError(ex);
            UpdateStatusText = message;
            UpdateCheckTooltip = message;
            UpdateCheckPhase = UpdateCheckButtonPhase.Failed;
            ScheduleUpdatePhaseReset();
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    private void ScheduleUpdatePhaseReset()
    {
        if (_disposed || UpdateCheckPhase is UpdateCheckButtonPhase.Idle or UpdateCheckButtonPhase.Checking)
        {
            return;
        }

        _scheduledUpdateResetGeneration = ++_updatePhaseResetGeneration;
        if (_updatePhaseResetTimer is null)
        {
            _updatePhaseResetTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(2800)
            };
            _updatePhaseResetTimer.Tick += (_, _) =>
            {
                _updatePhaseResetTimer?.Stop();
                if (_disposed || _scheduledUpdateResetGeneration != _updatePhaseResetGeneration || IsCheckingUpdates || HasPendingUpdate)
                {
                    return;
                }

                UpdateCheckPhase = UpdateCheckButtonPhase.Idle;
            };
        }
        else
        {
            _updatePhaseResetTimer.Stop();
        }

        _updatePhaseResetTimer.Start();
    }

    private void CancelUpdatePhaseResetTimer()
    {
        _updatePhaseResetGeneration++;
        _updatePhaseResetTimer?.Stop();
    }

    private bool CanCheckForUpdates() => !IsCheckingUpdates && !IsDownloadingUpdate;

    [RelayCommand(CanExecute = nameof(CanDownloadUpdate))]
    private async Task DownloadUpdateAsync()
    {
        IsDownloadingUpdate = true;
        IsUpdateDownloaded = false;
        UpdateDownloadProgress = 0.0;
        UpdateDownloadPercentText = "0%";
        UpdateDownloadErrorText = string.Empty;
        UpdateStatusText = "Downloading update...";
        try
        {
            await _updateService.DownloadUpdateAsync(
                percent => Dispatcher.UIThread.Post(() =>
                {
                    int clamped = Math.Clamp(percent, 0, 100);
                    UpdateDownloadProgress = clamped;
                    UpdateDownloadPercentText = string.Create(CultureInfo.InvariantCulture, $"{clamped}%");
                }))
                .ConfigureAwait(true);

            UpdateDownloadProgress = 100.0;
            UpdateDownloadPercentText = "100%";
            IsUpdateDownloaded = true;
            UpdateStatusText = "Applying update and restarting...";
            IsDownloadingUpdate = false;
            _updateService.ApplyDownloadedUpdateAndRestart();
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.DownloadUpdateAsync", ex);
            IsUpdateDownloaded = false;
            string errorMessage = AppUpdateService.FormatUpdateError(ex);
            UpdateDownloadErrorText = errorMessage;
            UpdateStatusText = errorMessage;
        }
        finally
        {
            IsDownloadingUpdate = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanInstallUpdate))]
    private void InstallUpdate()
    {
        try
        {
            _updateService.ApplyDownloadedUpdateAndRestart();
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.InstallUpdate", ex);
            UpdateStatusText = AppUpdateService.FormatUpdateError(ex);
        }
    }

    [RelayCommand]
    private void OpenGitHubRepo() => OpenExternalUrl(AppUpdateService.RepositoryUrl);

    [RelayCommand]
    private void OpenReleaseNotes()
    {
        IsLicensesDialogOpen = false;
        CloseConfirmation();
        _releaseNotesFetchGeneration++;
        IsLoadingReleaseNotes = false;

        ReleaseNotesDialogTitle = "Release Notes";
        ReleaseNotesDialogSubtitle = "Current and previous release";
        _activeReleaseNotesGitHubUrl = $"{AppUpdateService.RepositoryUrl}/releases";

        DisplayedChangelogReleases.Clear();
        ReleaseNotesFallbackMessage = string.Empty;

        string? markdown = LoadEmbeddedChangelogMarkdown();
        IReadOnlyList<ChangelogRelease> parsed = ChangelogParser.ParseDocument(markdown);
        IReadOnlyList<ChangelogRelease> selected = ChangelogParser.SelectCurrentAndPrevious(parsed, AppVersionLabel);
        foreach (ChangelogRelease release in selected)
        {
            DisplayedChangelogReleases.Add(release);
        }

        if (DisplayedChangelogReleases.Count == 0)
        {
            ReleaseNotesFallbackMessage = "Local release notes are unavailable in this build. You can view the full changelog on GitHub.";
        }

        OnPropertyChanged(nameof(HasDisplayedChangelogReleases));
        OnPropertyChanged(nameof(ShowReleaseNotesFallback));
        IsReleaseNotesDialogOpen = true;
    }

    [RelayCommand]
    private async Task ViewPendingUpdateChangelogAsync()
    {
        IsLicensesDialogOpen = false;
        CloseConfirmation();

        int generation = ++_releaseNotesFetchGeneration;
        string? targetVersion = PendingUpdateVersion;
        string displayVersion = string.IsNullOrWhiteSpace(targetVersion)
            ? "Update"
            : $"v{ChangelogParser.NormalizeVersion(targetVersion)}";

        ReleaseNotesDialogTitle = string.IsNullOrWhiteSpace(targetVersion)
            ? "Update Release Notes"
            : $"What's New in {displayVersion}";
        ReleaseNotesDialogSubtitle = "Incoming update";
        _activeReleaseNotesGitHubUrl = AppUpdateService.TryValidateSemVerTag(targetVersion, out string cleanVersion)
            ? $"{AppUpdateService.RepositoryUrl}/releases/tag/v{cleanVersion}"
            : $"{AppUpdateService.RepositoryUrl}/releases";

        DisplayedChangelogReleases.Clear();
        ReleaseNotesFallbackMessage = string.Empty;
        OnPropertyChanged(nameof(HasDisplayedChangelogReleases));
        OnPropertyChanged(nameof(ShowReleaseNotesFallback));
        IsReleaseNotesDialogOpen = true;

        string? markdown = PendingUpdateNotesMarkdown;
        if (string.IsNullOrWhiteSpace(markdown) && !string.IsNullOrWhiteSpace(targetVersion))
        {
            IsLoadingReleaseNotes = true;
            try
            {
                markdown = await _updateService.FetchReleaseNotesMarkdownAsync(targetVersion).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                CrashLogger.LogException("SettingsViewModel.ViewPendingUpdateChangelogAsync", ex);
                markdown = null;
            }
            finally
            {
                if (!_disposed && generation == _releaseNotesFetchGeneration)
                {
                    IsLoadingReleaseNotes = false;
                }
            }

            if (_disposed || generation != _releaseNotesFetchGeneration)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(markdown))
            {
                PendingUpdateNotesMarkdown = markdown;
            }
        }
        else
        {
            IsLoadingReleaseNotes = false;
        }

        ChangelogRelease? parsed = ChangelogParser.ParseSingleRelease(displayVersion, releaseDate: null, markdown);
        if (parsed is not null)
        {
            DisplayedChangelogReleases.Add(parsed);
        }
        else
        {
            ReleaseNotesFallbackMessage = "Release notes aren't available offline right now. You can view the full changelog on GitHub.";
        }

        OnPropertyChanged(nameof(HasDisplayedChangelogReleases));
        OnPropertyChanged(nameof(ShowReleaseNotesFallback));
    }

    [RelayCommand]
    private void CloseReleaseNotesDialog()
    {
        _releaseNotesFetchGeneration++;
        IsLoadingReleaseNotes = false;
        IsReleaseNotesDialogOpen = false;
    }

    [RelayCommand]
    private void OpenFullChangelogOnGitHub() => OpenExternalUrl(_activeReleaseNotesGitHubUrl);

    [RelayCommand]
    private void OpenLicensesDialog()
    {
        CloseReleaseNotesDialog();
        CloseConfirmation();
        IsLicensesDialogOpen = true;
    }

    [RelayCommand]
    private void CloseLicensesDialog() => IsLicensesDialogOpen = false;

    internal static string? LoadEmbeddedChangelogMarkdown()
    {
        const string resourceName = "Miharu.Desktop.Assets.CHANGELOG.md";
        Assembly assembly = typeof(SettingsViewModel).Assembly;
        using Stream? stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
