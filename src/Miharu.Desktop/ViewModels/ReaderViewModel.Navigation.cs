using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Abstractions;
using Miharu.Core.Imaging;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Reader;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Imaging;
using Miharu.ReadingEngine.Caching;
using Miharu.ReadingEngine.Layout;
using Miharu.ReadingEngine.Session;
using SkiaSharp;

namespace Miharu.Desktop.ViewModels;

public sealed partial class ReaderViewModel : ObservableObject, IAsyncDisposable
{
    partial void OnScrubberPageNumberChanged(double value)
    {
        if (_isSyncingScrubber || _closed)
        {
            return;
        }

        int targetIndex = Math.Clamp((int)Math.Round(value) - 1, 0, Math.Max(0, _session.CurrentChapterPageCount - 1));
        if (targetIndex == _session.PageIndex)
        {
            return;
        }

        int previousPageIndex = _session.PageIndex;
        NavigationResult result = _session.GoToPage(targetIndex);
        HandleNavigationResult(result, scrollWebtoon: true, previousPageIndex);
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSelectedChapterChanged(Chapter? value)
    {
        if (_isSyncingChapterPicker || value is null || _closed || value.Id == _session.CurrentChapter.Id)
        {
            return;
        }

        _ = SwitchToChapterAsync(value.Id, initialPageIndex: 0);
    }

    public void SyncFullscreenState(bool isFullscreen) => IsFullscreen = isFullscreen;

    /// <summary>
    /// Returns an independent ref-counted lease for <paramref name="pageIndex"/> if decoded in memory,
    /// or <see langword="null"/> if still loading. Caller owns and must dispose the returned lease.
    /// </summary>
    public PageLease<DecodedPage>? TryAcquireRenderLease(int pageIndex)
    {
        if (_closed)
        {
            return null;
        }

        if (_activeLeases.TryGetValue(pageIndex, out PageLease<DecodedPage>? activeLease) && !activeLease.IsDisposed)
        {
            try
            {
                return activeLease.AcquireDuplicate();
            }
            catch (ObjectDisposedException)
            {
                // Fall through to cache lookup.
            }
        }

        var key = new PageCacheKey(_session.CurrentChapter.Id, pageIndex);
        return _cacheCoordinator.TryGetCachedPage(key, out PageLease<DecodedPage>? cachedLease)
            ? cachedLease
            : null;
    }

    public PageDimensions GetKnownPageDimensions(int pageIndex) =>
        pageIndex >= 0 && pageIndex < _currentChapterDimensions.Length
            ? _currentChapterDimensions[pageIndex]
            : default;

    public IReadOnlyList<PageDimensions> GetAllPageDimensions() => _currentChapterDimensions;

    /// <summary>
    /// Called by <see cref="ReaderCanvas"/> in Webtoon mode when scroll position changes the visible range.
    /// </summary>
    public void NotifyWebtoonViewport(int anchorPageIndex, int firstBufferedIndex, int lastBufferedIndex)
    {
        if (_closed || _session.ReadingMode != ReadingMode.Webtoon || _session.CurrentChapterPageCount == 0)
        {
            return;
        }

        Guid chapterId = _session.CurrentChapter.Id;

        if (anchorPageIndex >= 0 && anchorPageIndex != _session.PageIndex)
        {
            _session.GoToPage(anchorPageIndex);
            SyncSessionProperties();
        }

        int clampedFirst = Math.Clamp(firstBufferedIndex, 0, _session.CurrentChapterPageCount - 1);
        int effectiveLast = _forwardPreloadNextPages.HasValue
            ? Math.Max(lastBufferedIndex, _session.PageIndex + _forwardPreloadNextPages.Value)
            : lastBufferedIndex;
        int clampedLast = Math.Clamp(effectiveLast, clampedFirst, _session.CurrentChapterPageCount - 1);

        var desired = new List<PageCacheKey>(clampedLast - clampedFirst + 1);
        for (int i = clampedFirst; i <= clampedLast; i++)
        {
            desired.Add(new PageCacheKey(chapterId, i));
        }

        _cacheCoordinator.UpdatePreloadWindow(desired);

        // Ensure visible pages that are not yet cached trigger a UI invalidation when they complete.
        for (int i = clampedFirst; i <= clampedLast; i++)
        {
            var key = new PageCacheKey(chapterId, i);
            if (!_cacheCoordinator.TryGetCachedPage(key, out PageLease<DecodedPage>? existing))
            {
                _ = EnsureWebtoonPageLoadedAsync(chapterId, i);
            }
            else
            {
                existing.Dispose();
            }
        }
    }

    public double SetZoomFactor(double zoomFactor)
    {
        _session.SetZoomFactor(zoomFactor);
        ZoomFactor = _session.ZoomFactor;
        RenderInvalidated?.Invoke(this, EventArgs.Empty);
        return ZoomFactor;
    }

    public void HandleLeftZoneClick()
    {
        if (IsRightToLeft)
        {
            NextPage();
        }
        else
        {
            PreviousPage();
        }
    }

    public void HandleRightZoneClick()
    {
        if (IsRightToLeft)
        {
            PreviousPage();
        }
        else
        {
            NextPage();
        }
    }

    public void RevealHud()
    {
        IsHudVisible = true;
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    public void HideHud()
    {
        if (IsSettingsOpen || IsThumbnailStripOpen || IsAnyTopMenuOpen || IsShowingInterstitial)
        {
            return;
        }

        IsHudVisible = false;
    }

    [RelayCommand]
    private void ToggleHud()
    {
        if (IsAnyTopMenuOpen)
        {
            CloseTopPopups();
            return;
        }

        if (IsSettingsOpen)
        {
            IsSettingsOpen = false;
            return;
        }

        if (IsHudVisible)
        {
            IsModePopupOpen = false;
            IsFitPopupOpen = false;
            IsThumbnailStripOpen = false;
            IsHudVisible = false;
        }
        else
        {
            IsHudVisible = true;
            HudActivityDetected?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand]
    private void ToggleModePopup()
    {
        if (_closed)
        {
            return;
        }

        IsModePopupOpen = !IsModePopupOpen;
    }

    [RelayCommand]
    private void ToggleFitPopup()
    {
        if (_closed)
        {
            return;
        }

        IsFitPopupOpen = !IsFitPopupOpen;
    }

    [RelayCommand]
    private void CloseTopPopups()
    {
        IsModePopupOpen = false;
        IsFitPopupOpen = false;
    }

    [RelayCommand]
    private void SelectReadingModeFromMenu(ReadingMode mode)
    {
        IsModePopupOpen = false;
        SetReadingMode(mode);
    }

    [RelayCommand]
    private void SelectFitModeFromMenu(FitMode fitMode)
    {
        IsFitPopupOpen = false;
        SetFitMode(fitMode);
    }

    [RelayCommand]
    private void SetPageTransitionMode(PageTransitionMode mode)
    {
        if (_closed || !Enum.IsDefined(mode))
        {
            return;
        }

        PageTransitionMode = mode;
        QueueItemSettingsSave();
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ToggleSettings()
    {
        IsSettingsOpen = !IsSettingsOpen;
        if (IsSettingsOpen)
        {
            CloseTopPopups();
            IsHudVisible = true;
        }
        else
        {
            HudActivityDetected?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand]
    private void CloseSettings()
    {
        if (!IsSettingsOpen)
        {
            return;
        }

        IsSettingsOpen = false;
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void NextPage()
    {
        if (_closed)
        {
            return;
        }

        int previousPageIndex = _session.PageIndex;
        NavigationResult result = _session.Next();
        HandleNavigationResult(result, scrollWebtoon: true, previousPageIndex);
    }

    [RelayCommand]
    private void PreviousPage()
    {
        if (_closed)
        {
            return;
        }

        int previousPageIndex = _session.PageIndex;
        NavigationResult result = _session.Previous();
        HandleNavigationResult(result, scrollWebtoon: true, previousPageIndex);
    }

    [RelayCommand]
    private void FirstPage()
    {
        if (_closed)
        {
            return;
        }

        int previousPageIndex = _session.PageIndex;
        NavigationResult result = _session.GoToPage(0);
        HandleNavigationResult(result, scrollWebtoon: true, previousPageIndex);
    }

    [RelayCommand]
    private void LastPage()
    {
        if (_closed || _session.CurrentChapterPageCount <= 0)
        {
            return;
        }

        int previousPageIndex = _session.PageIndex;
        NavigationResult result = _session.GoToPage(_session.CurrentChapterPageCount - 1);
        HandleNavigationResult(result, scrollWebtoon: true, previousPageIndex);
    }

    [RelayCommand(CanExecute = nameof(HasPreviousChapter))]
    private void PreviousChapter()
    {
        if (!HasPreviousChapter || _closed)
        {
            return;
        }

        Chapter target = Chapters[_session.ChapterIndex - 1];
        _ = SwitchToChapterGuardedAsync(target.Id, initialPageIndex: 0);
    }

    [RelayCommand(CanExecute = nameof(HasNextChapter))]
    private void NextChapter()
    {
        if (!HasNextChapter || _closed)
        {
            return;
        }

        Chapter target = Chapters[_session.ChapterIndex + 1];
        _ = SwitchToChapterGuardedAsync(target.Id, initialPageIndex: 0);
    }

    [RelayCommand]
    private void SelectReaderSettingsTab() => SelectedSettingsTabIndex = 0;

    [RelayCommand]
    private void SelectColorFilterTab() => SelectedSettingsTabIndex = 1;

    [RelayCommand]
    private void ConfirmInterstitial()
    {
        if (_closed)
        {
            return;
        }

        NavigationResult result = _session.ConfirmInterstitial();
        HandleNavigationResult(result, scrollWebtoon: true);
    }

    [RelayCommand]
    private void DismissInterstitial()
    {
        if (_closed)
        {
            return;
        }

        NavigationResult result = _session.DismissInterstitial();
        HandleNavigationResult(result, scrollWebtoon: false);
    }

    [RelayCommand]
    private void ZoomIn() => SetZoomFactor(ZoomFactor * 1.2);

    [RelayCommand]
    private void ZoomOut() => SetZoomFactor(ZoomFactor / 1.2);

    [RelayCommand]
    private void ResetZoom()
    {
        SetZoomFactor(1.0);
        NavigationResetRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ToggleFullscreen()
    {
        _onFullscreenRequested(!IsFullscreen);
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private Task ExitReaderAsync() => _onExitRequested();

    /// <summary>
}
