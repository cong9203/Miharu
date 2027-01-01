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
    partial void OnPixivRefreshTokenChanged(string value)
    {
        if (_isSyncing)
        {
            return;
        }

        string normalized = value?.Trim() ?? string.Empty;
        _pixivAuthService.ConfigureRefreshToken(normalized);
        _settingsService.Update(s => s with { PixivRefreshToken = normalized });
        _pixivSyncBus.NotifyAuthStateChanged();

        if (string.IsNullOrWhiteSpace(normalized))
        {
            IsPixivAuthSuccess = false;
            IsPixivAuthError = false;
            PixivAuthStatusText = string.Empty;
        }
    }

    partial void OnIsPixivTokenRevealedChanged(bool value)
    {
        OnPropertyChanged(nameof(PixivTokenPasswordChar));
        OnPropertyChanged(nameof(PixivTokenRevealIcon));
        OnPropertyChanged(nameof(PixivTokenRevealTooltip));
    }

    partial void OnIsCheckingPixivTokenChanged(bool value) => CheckPixivTokenCommand.NotifyCanExecuteChanged();

    partial void OnPixivAuthStatusTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasPixivAuthStatus));
        OnPropertyChanged(nameof(IsPixivAuthNeutral));
    }

    partial void OnIsPixivAuthSuccessChanged(bool value) => OnPropertyChanged(nameof(IsPixivAuthNeutral));

    partial void OnIsPixivAuthErrorChanged(bool value) => OnPropertyChanged(nameof(IsPixivAuthNeutral));

    partial void OnPixivReadingQualityChanged(PixivReadingQuality value)
    {
        OnPropertyChanged(nameof(IsPixivFastQuality));
        OnPropertyChanged(nameof(IsPixivGoodQuality));
        OnPropertyChanged(nameof(IsPixivOriginalQuality));

        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { PixivReadingQuality = value });
    }

    partial void OnPixivPreloadNextPagesChanged(double value)
    {
        int clamped = PixivPreloadWindowCalculator.ClampPreloadCount((int)Math.Round(value));
        if (Math.Abs(value - clamped) > 0.001)
        {
            PixivPreloadNextPages = clamped;
            return;
        }

        OnPropertyChanged(nameof(PixivPreloadValueLabel));

        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { PixivPreloadNextPages = clamped });
    }

    partial void OnShowPixivInSidebarChanged(bool value)
    {
        if (!_isSyncing)
        {
            _settingsService.Update(s => s with { ShowPixivInSidebar = value });
        }
    }

    partial void OnShowMangaDexInSidebarChanged(bool value)
    {
        if (!_isSyncing)
        {
            _settingsService.Update(s => s with { ShowMangaDexInSidebar = value });
        }
    }

    partial void OnMangaDexReadingQualityChanged(MangaDexReadingQuality value)
    {
        OnPropertyChanged(nameof(IsMangaDexDataSaverQuality));
        OnPropertyChanged(nameof(IsMangaDexOriginalQuality));
        if (!_isSyncing)
        {
            _settingsService.Update(s => s with { MangaDexReadingQuality = value });
        }
    }

    partial void OnMangaDexPreloadNextPagesChanged(double value)
    {
        int clamped = MangaDexPreloadHelper.ClampPreloadCount((int)Math.Round(value));
        if (Math.Abs(value - clamped) > 0.001)
        {
            MangaDexPreloadNextPages = clamped;
            return;
        }

        OnPropertyChanged(nameof(MangaDexPreloadValueLabel));
        if (!_isSyncing)
        {
            _settingsService.Update(s => s with { MangaDexPreloadNextPages = clamped });
        }
    }

    partial void OnMangaDexAutoDownloadUpdatesChanged(bool value)
    {
        if (!_isSyncing)
        {
            _settingsService.Update(s => s with { MangaDexAutoDownloadUpdates = value });
        }
    }

    [RelayCommand]
    private void SelectMangaDexDataSaverQuality() => MangaDexReadingQuality = MangaDexReadingQuality.DataSaver;

    [RelayCommand]
    private void SelectMangaDexOriginalQuality() => MangaDexReadingQuality = MangaDexReadingQuality.Original;

    [RelayCommand]
    private void ToggleMangaDexLanguage(string? code)
    {
        if (string.Equals(code, "all", StringComparison.OrdinalIgnoreCase))
        {
            ApplyMangaDexLanguages([]);
            return;
        }

        string normalized = MangaDexLanguage.NormalizeCode(code);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return;
        }

        var current = new List<string>(_settingsService.Current.MangaDexChapterLanguages);
        int idx = current.FindIndex(c => string.Equals(c, normalized, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            current.RemoveAt(idx);
        }
        else
        {
            current.Add(normalized);
        }

        ApplyMangaDexLanguages(current);
    }

    [RelayCommand]
    private void ToggleMangaDexContentRating(string? rating)
    {
        if (string.IsNullOrWhiteSpace(rating))
        {
            return;
        }

        string normalized = rating.Trim().ToLowerInvariant();
        var current = new List<string>(_settingsService.Current.MangaDexContentRatings);
        int idx = current.FindIndex(r => string.Equals(r, normalized, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            // Always keep at least one content rating selected.
            if (current.Count <= 1)
            {
                SyncMangaDexRatingToggles(current);
                return;
            }

            current.RemoveAt(idx);
        }
        else
        {
            current.Add(normalized);
        }

        string[] sanitized = MangaDexContentRating.SanitizeRatings(current);
        SyncMangaDexRatingToggles(sanitized);
        _settingsService.Update(s => s with { MangaDexContentRatings = sanitized });
    }

    private void ApplyMangaDexLanguages(IReadOnlyList<string> languages)
    {
        string[] sanitized = MangaDexLanguage.SanitizeCodes(languages, allowEmptyForAll: true);
        SyncMangaDexLanguageToggles(sanitized);
        _settingsService.Update(s => s with { MangaDexChapterLanguages = sanitized });
    }

    private void SyncMangaDexLanguageToggles(IReadOnlyList<string> languages)
    {
        bool prev = _isSyncing;
        _isSyncing = true;
        try
        {
            bool isAll = languages.Count == 0;
            IsMangaDexLangAll = isAll;
            IsMangaDexLangEn = !isAll && languages.Contains(MangaDexLanguage.English, StringComparer.OrdinalIgnoreCase);
            IsMangaDexLangVi = !isAll && languages.Contains(MangaDexLanguage.Vietnamese, StringComparer.OrdinalIgnoreCase);
            IsMangaDexLangJa = !isAll && languages.Contains(MangaDexLanguage.Japanese, StringComparer.OrdinalIgnoreCase);
            IsMangaDexLangKo = !isAll && languages.Contains(MangaDexLanguage.Korean, StringComparer.OrdinalIgnoreCase);
            IsMangaDexLangZh = !isAll && languages.Contains(MangaDexLanguage.Chinese, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            _isSyncing = prev;
        }
    }

    private void SyncMangaDexRatingToggles(IReadOnlyList<string> ratings)
    {
        bool prev = _isSyncing;
        _isSyncing = true;
        try
        {
            IsMangaDexRatingSafe = ratings.Contains(MangaDexContentRating.Safe, StringComparer.OrdinalIgnoreCase);
            IsMangaDexRatingSuggestive = ratings.Contains(MangaDexContentRating.Suggestive, StringComparer.OrdinalIgnoreCase);
            IsMangaDexRatingErotica = ratings.Contains(MangaDexContentRating.Erotica, StringComparer.OrdinalIgnoreCase);
            IsMangaDexRatingPornographic = ratings.Contains(MangaDexContentRating.Pornographic, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            _isSyncing = prev;
        }
    }

    [RelayCommand]
    private void TogglePixivTokenReveal() => IsPixivTokenRevealed = !IsPixivTokenRevealed;

    [RelayCommand]
    private void SelectPixivFastQuality() => PixivReadingQuality = PixivReadingQuality.Fast;

    [RelayCommand]
    private void SelectPixivGoodQuality() => PixivReadingQuality = PixivReadingQuality.Good;

    [RelayCommand]
    private void SelectPixivOriginalQuality() => PixivReadingQuality = PixivReadingQuality.Original;

    [RelayCommand(CanExecute = nameof(CanCheckPixivToken))]
    private async Task CheckPixivTokenAsync()
    {
        CancellationTokenSource? previous = Interlocked.Exchange(ref _pixivCheckCts, new CancellationTokenSource());
        previous?.Cancel();
        previous?.Dispose();

        CancellationToken ct = _pixivCheckCts?.Token ?? CancellationToken.None;
        string token = PixivRefreshToken?.Trim() ?? string.Empty;

        IsCheckingPixivToken = true;
        IsPixivAuthSuccess = false;
        IsPixivAuthError = false;
        PixivAuthStatusText = "Checking...";

        try
        {
            PixivAuthValidationResult result = await _pixivAuthService
                .ValidateRefreshTokenAsync(token, ct)
                .ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            if (result.IsValid)
            {
                string finalToken = result.UpdatedRefreshToken ?? token;
                if (!string.Equals(finalToken, _settingsService.Current.PixivRefreshToken, StringComparison.Ordinal))
                {
                    _settingsService.Update(s => s with { PixivRefreshToken = finalToken });
                }

                IsPixivAuthSuccess = true;
                IsPixivAuthError = false;
                PixivAuthStatusText = $"Logged in as {result.UserName ?? "Pixiv User"}";
                _pixivSyncBus.NotifyAuthStateChanged();
            }
            else
            {
                IsPixivAuthSuccess = false;
                IsPixivAuthError = true;
                PixivAuthStatusText = result.ErrorMessage ?? "Invalid or expired refresh token.";
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer validation or close.
        }
        catch (Exception)
        {
            if (!_disposed)
            {
                IsPixivAuthSuccess = false;
                IsPixivAuthError = true;
                PixivAuthStatusText = "Could not verify Pixiv token.";
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsCheckingPixivToken = false;
            }
        }
    }

    private bool CanCheckPixivToken() => !IsCheckingPixivToken;

    partial void OnGalleryDlStateChanged(GalleryDlInstallState value)
    {
        OnPropertyChanged(nameof(IsGalleryDlInstalledUpToDate));
        OnPropertyChanged(nameof(IsGalleryDlUpdateAvailable));
        OnPropertyChanged(nameof(IsGalleryDlNotInstalled));
        OnPropertyChanged(nameof(ShowGalleryDlPrimaryInstallButton));
        OnPropertyChanged(nameof(GalleryDlPrimaryActionLabel));
    }

    partial void OnGalleryDlLatestVersionLabelChanged(string value) =>
        OnPropertyChanged(nameof(HasGalleryDlLatestVersion));

    partial void OnGalleryDlStatusMessageChanged(string value) =>
        OnPropertyChanged(nameof(HasGalleryDlStatusMessage));

    partial void OnIsGalleryDlBusyChanged(bool value)
    {
        CheckGalleryDlCommand.NotifyCanExecuteChanged();
        DownloadOrUpdateGalleryDlCommand.NotifyCanExecuteChanged();
    }

    partial void OnGalleryDlDownloadProgressChanged(double value) =>
        OnPropertyChanged(nameof(GalleryDlDownloadProgressLabel));

    partial void OnSelectedDownloadFileNamingFormatChanged(SettingsOptionItem<DownloadFileNamingFormat> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DownloadFileNamingFormat = value.Value });
    }

    partial void OnDownloadGenerateComicInfoXmlChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _settingsService.Update(s => s with { DownloadGenerateComicInfoXml = value });
    }

    partial void OnSelectedMaxConcurrentDownloadsChanged(SettingsOptionItem<int> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { DownloadMaxConcurrent = value.Value });
        _downloadQueueService.NotifySettingsChanged();
    }

    partial void OnSelectedPixivOutputFormatChanged(SettingsOptionItem<DownloadOutputFormat> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { PixivDownloadRule = s.PixivDownloadRule with { OutputFormat = value.Value } });
    }

    partial void OnPixivSubfolderPatternChanged(string value)
    {
        if (_isSyncing || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        _settingsService.Update(s => s with { PixivDownloadRule = s.PixivDownloadRule with { SubfolderPattern = value.Trim() } });
    }

    partial void OnSelectedMangaDexOutputFormatChanged(SettingsOptionItem<DownloadOutputFormat> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { MangaDexDownloadRule = s.MangaDexDownloadRule with { OutputFormat = value.Value } });
    }

    partial void OnMangaDexSubfolderPatternChanged(string value)
    {
        if (_isSyncing || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        _settingsService.Update(s => s with { MangaDexDownloadRule = s.MangaDexDownloadRule with { SubfolderPattern = value.Trim() } });
    }

    partial void OnSelectedHitomiOutputFormatChanged(SettingsOptionItem<DownloadOutputFormat> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { HitomiDownloadRule = s.HitomiDownloadRule with { OutputFormat = value.Value } });
    }

    partial void OnHitomiSubfolderPatternChanged(string value)
    {
        if (_isSyncing || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        _settingsService.Update(s => s with { HitomiDownloadRule = s.HitomiDownloadRule with { SubfolderPattern = value.Trim() } });
    }

    partial void OnSelectedOtherOutputFormatChanged(SettingsOptionItem<DownloadOutputFormat> value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _settingsService.Update(s => s with { OtherDownloadRule = s.OtherDownloadRule with { OutputFormat = value.Value } });
    }

    partial void OnOtherSubfolderPatternChanged(string value)
    {
        if (_isSyncing || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        _settingsService.Update(s => s with { OtherDownloadRule = s.OtherDownloadRule with { SubfolderPattern = value.Trim() } });
    }

    [RelayCommand]
    private async Task BrowseDownloadDirectoryAsync()
    {
        string? folder = await _folderPicker.PickFolderAsync("Select Default Download Folder").ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        DownloadDirectory = folder;
        _settingsService.Update(s => s with { DownloadDirectory = folder });
    }

    [RelayCommand]
    private void OpenDownloadDirectory() => OpenDirectoryInExplorer(DownloadDirectory);

    [RelayCommand(CanExecute = nameof(CanRunGalleryDlAction))]
    private async Task CheckGalleryDlAsync()
    {
        CancellationTokenSource nextCts = ResetGalleryDlCts();
        CancellationToken ct = nextCts.Token;

        IsGalleryDlBusy = true;
        IsGalleryDlError = false;
        GalleryDlStatusMessage = "Checking Codeberg Releases for gallery-dl.exe...";

        try
        {
            GalleryDlToolStatus status = await _galleryDlToolManager.CheckLatestReleaseAsync(ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            ApplyGalleryDlStatus(status, isError: status.LatestVersion is null && status.StatusMessage.Contains("Unable", StringComparison.OrdinalIgnoreCase));
        }
        catch (OperationCanceledException)
        {
            // Superseded or disposed.
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.CheckGalleryDlAsync", ex);
            if (!_disposed)
            {
                IsGalleryDlError = true;
                GalleryDlStatusMessage = ex.Message;
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsGalleryDlBusy = false;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunGalleryDlAction))]
    private async Task DownloadOrUpdateGalleryDlAsync()
    {
        if (_downloadQueueService.HasActiveGalleryDlJobs())
        {
            IsGalleryDlError = true;
            GalleryDlStatusMessage = "Pause or wait for active Hitomi.la / gallery-dl downloads before updating gallery-dl.exe.";
            return;
        }

        CancellationTokenSource nextCts = ResetGalleryDlCts();
        CancellationToken ct = nextCts.Token;

        IsGalleryDlBusy = true;
        IsGalleryDlDownloading = true;
        IsGalleryDlError = false;
        GalleryDlDownloadProgress = 0;
        GalleryDlStatusMessage = "Downloading gallery-dl.exe from official mikf/gallery-dl Codeberg releases...";

        var progress = new Progress<double>(percent =>
        {
            if (!_disposed)
            {
                GalleryDlDownloadProgress = percent;
            }
        });

        try
        {
            GalleryDlToolStatus status = await _galleryDlToolManager
                .DownloadOrUpdateAsync(progress, _downloadQueueService.HasActiveGalleryDlJobs, ct)
                .ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            ApplyGalleryDlStatus(status, isError: false);
        }
        catch (OperationCanceledException)
        {
            // Superseded or disposed.
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.DownloadOrUpdateGalleryDlAsync", ex);
            if (!_disposed)
            {
                IsGalleryDlError = true;
                GalleryDlStatusMessage = ex.Message;
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsGalleryDlDownloading = false;
                IsGalleryDlBusy = false;
            }
        }
    }

    private bool CanRunGalleryDlAction() => !IsGalleryDlBusy;

    private void ApplyGalleryDlQuickStatus()
    {
        if (_disposed || IsGalleryDlBusy)
        {
            return;
        }

        GalleryDlToolStatus quick = _galleryDlToolManager.GetQuickInstalledStatus();
        if (GalleryDlState == GalleryDlInstallState.UpdateAvailable &&
            quick.State == GalleryDlInstallState.UpToDate &&
            !string.IsNullOrWhiteSpace(GalleryDlLatestVersionLabel))
        {
            return;
        }

        ApplyGalleryDlStatus(quick, isError: false);
    }

    private async Task RefreshGalleryDlInstalledStatusAsync()
    {
        if (_disposed || IsGalleryDlBusy)
        {
            return;
        }

        // Skip subprocess probe when quick check already confirmed missing or has a cached version.
        GalleryDlToolStatus quick = _galleryDlToolManager.GetQuickInstalledStatus();
        if (quick.State == GalleryDlInstallState.NotInstalled ||
            !string.IsNullOrWhiteSpace(quick.InstalledVersion))
        {
            if (!(GalleryDlState == GalleryDlInstallState.UpdateAvailable &&
                  quick.State == GalleryDlInstallState.UpToDate &&
                  !string.IsNullOrWhiteSpace(GalleryDlLatestVersionLabel)))
            {
                ApplyGalleryDlStatus(quick, isError: false);
            }

            return;
        }

        try
        {
            GalleryDlToolStatus status = await _galleryDlToolManager.GetInstalledStatusAsync().ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            if (GalleryDlState == GalleryDlInstallState.UpdateAvailable && status.State == GalleryDlInstallState.UpToDate && !string.IsNullOrWhiteSpace(GalleryDlLatestVersionLabel))
            {
                // Preserve already-known UpdateAvailable state until updated or rechecked.
                return;
            }

            ApplyGalleryDlStatus(status, isError: false);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SettingsViewModel.RefreshGalleryDlInstalledStatusAsync", ex);
        }
    }

    private void ApplyGalleryDlStatus(GalleryDlToolStatus status, bool isError)
    {
        GalleryDlState = status.State;
        GalleryDlVersionLabel = string.IsNullOrWhiteSpace(status.InstalledVersion)
            ? (status.State == GalleryDlInstallState.NotInstalled ? "Not installed" : "Installed")
            : $"v{status.InstalledVersion}";
        GalleryDlLatestVersionLabel = string.IsNullOrWhiteSpace(status.LatestVersion)
            ? string.Empty
            : $"Latest: v{status.LatestVersion}";
        GalleryDlStatusMessage = status.StatusMessage;
        IsGalleryDlError = isError;
    }

    private CancellationTokenSource ResetGalleryDlCts()
    {
        var next = new CancellationTokenSource();
        CancellationTokenSource? prev = Interlocked.Exchange(ref _galleryDlCts, next);
        prev?.Cancel();
        prev?.Dispose();
        return next;
    }
}
