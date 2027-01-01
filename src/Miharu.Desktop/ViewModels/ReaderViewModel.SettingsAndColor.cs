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
    partial void OnSeriesTitleChanged(string value)
    {
        OnPropertyChanged(nameof(PrimaryHudTitle));
        OnPropertyChanged(nameof(SecondaryHudTitle));
        OnPropertyChanged(nameof(HasSecondaryHudTitle));
    }

    partial void OnChapterTitleChanged(string value)
    {
        OnPropertyChanged(nameof(PrimaryHudTitle));
        OnPropertyChanged(nameof(SecondaryHudTitle));
        OnPropertyChanged(nameof(HasSecondaryHudTitle));
    }

    partial void OnReadingModeChanged(ReadingMode value)
    {
        OnPropertyChanged(nameof(IsSinglePageMode));
        OnPropertyChanged(nameof(IsDoublePageMode));
        OnPropertyChanged(nameof(IsWebtoonMode));
        OnPropertyChanged(nameof(IsLeftToRightDirection));
        OnPropertyChanged(nameof(IsRightToLeftDirection));
        OnPropertyChanged(nameof(IsVerticalDirection));
        OnPropertyChanged(nameof(CurrentReadingModeLabel));
        OnPropertyChanged(nameof(CurrentReadingModeIcon));
    }

    partial void OnReadingDirectionChanged(ReadingDirection value)
    {
        OnPropertyChanged(nameof(IsRightToLeft));
        OnPropertyChanged(nameof(IsLeftToRight));
        OnPropertyChanged(nameof(IsLeftToRightDirection));
        OnPropertyChanged(nameof(IsRightToLeftDirection));
    }

    partial void OnFitModeChanged(FitMode value)
    {
        OnPropertyChanged(nameof(IsFitHeight));
        OnPropertyChanged(nameof(IsFitWidth));
        OnPropertyChanged(nameof(IsFitBest));
        OnPropertyChanged(nameof(IsFitOriginal));
        OnPropertyChanged(nameof(CurrentFitModeLabel));
        OnPropertyChanged(nameof(CurrentFitModeIcon));
    }

    partial void OnPageTransitionModeChanged(PageTransitionMode value)
    {
        OnPropertyChanged(nameof(IsDefaultPageTransition));
        OnPropertyChanged(nameof(IsSmoothPageTransition));
    }

    partial void OnIsModePopupOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAnyTopMenuOpen));
        if (value)
        {
            IsFitPopupOpen = false;
            IsSettingsOpen = false;
            IsHudVisible = true;
        }
        else
        {
            HudActivityDetected?.Invoke(this, EventArgs.Empty);
        }
    }

    partial void OnIsFitPopupOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAnyTopMenuOpen));
        if (value)
        {
            IsModePopupOpen = false;
            IsSettingsOpen = false;
            IsHudVisible = true;
        }
        else
        {
            HudActivityDetected?.Invoke(this, EventArgs.Empty);
        }
    }

    partial void OnBackgroundToneChanged(ReaderBackgroundTone value)
    {
        OnPropertyChanged(nameof(IsThemeBackground));
        OnPropertyChanged(nameof(IsDarkBackground));
        OnPropertyChanged(nameof(IsPureBlackBackground));
        RenderInvalidated?.Invoke(this, EventArgs.Empty);
    }

    partial void OnZoomFactorChanged(double value)
    {
        OnPropertyChanged(nameof(IsZoomed));
        OnPropertyChanged(nameof(ZoomPercentText));
    }

    partial void OnIsFullscreenChanged(bool value)
    {
        OnPropertyChanged(nameof(FullscreenIcon));
        OnPropertyChanged(nameof(FullscreenTooltip));
    }

    partial void OnSelectedSettingsTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsReaderSettingsTabSelected));
        OnPropertyChanged(nameof(IsColorFilterTabSelected));
    }

    partial void OnAutoCropWhiteMarginsChanged(bool value)
    {
        if (_isInitializingSettings || _closed)
        {
            return;
        }

        RenderInvalidated?.Invoke(this, EventArgs.Empty);
        QueueItemSettingsSave();
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    partial void OnIsGrayscaleFilterChanged(bool value) => OnColorFilterValueChanged();

    partial void OnBrightnessFilterChanged(double value)
    {
        OnPropertyChanged(nameof(BrightnessReadout));
        OnColorFilterValueChanged();
    }

    partial void OnSaturationFilterChanged(double value)
    {
        OnPropertyChanged(nameof(SaturationReadout));
        OnColorFilterValueChanged();
    }

    partial void OnContrastFilterChanged(double value)
    {
        OnPropertyChanged(nameof(ContrastReadout));
        OnColorFilterValueChanged();
    }

    partial void OnSepiaFilterChanged(double value)
    {
        OnPropertyChanged(nameof(SepiaReadout));
        OnColorFilterValueChanged();
    }

    partial void OnHueFilterChanged(double value)
    {
        OnPropertyChanged(nameof(HueReadout));
        OnColorFilterValueChanged();
    }

    /// <summary>
    /// Synchronizes fullscreen state from <see cref="MainWindow"/>.
    /// </summary>

    [RelayCommand]
    private void ResetColorFilters()
    {
        if (_closed)
        {
            return;
        }

        _isInitializingSettings = true;
        try
        {
            IsGrayscaleFilter = false;
            BrightnessFilter = 0.0;
            SaturationFilter = 0.0;
            ContrastFilter = 0.0;
            SepiaFilter = 0.0;
            HueFilter = 0.0;
        }
        finally
        {
            _isInitializingSettings = false;
        }

        OnPropertyChanged(nameof(BrightnessReadout));
        OnPropertyChanged(nameof(SaturationReadout));
        OnPropertyChanged(nameof(ContrastReadout));
        OnPropertyChanged(nameof(SepiaReadout));
        OnPropertyChanged(nameof(HueReadout));
        OnColorFilterValueChanged();
    }

    [RelayCommand]
    private void SetReadingMode(ReadingMode mode)
    {
        if (_closed)
        {
            return;
        }

        if (mode == ReadingMode.Webtoon)
        {
            if (_session.ReadingMode != ReadingMode.Webtoon)
            {
                _lastNonWebtoonMode = _session.ReadingMode;
            }
        }
        else
        {
            _lastNonWebtoonMode = mode;
            if (_session.ReadingDirection != _lastHorizontalDirection)
            {
                _session.SetReadingDirection(_lastHorizontalDirection);
                ReadingDirection = _session.ReadingDirection;
            }
        }

        _session.SetReadingMode(mode);
        ReadingMode = _session.ReadingMode;

        if (mode == ReadingMode.Webtoon && FitMode == FitMode.FitHeight)
        {
            _session.SetFitMode(FitMode.FitWidth);
            FitMode = _session.FitMode;
        }

        SyncSessionProperties();
        NavigationResetRequested?.Invoke(this, EventArgs.Empty);
        _ = LoadVisiblePagesAsync();

        if (mode == ReadingMode.Webtoon)
        {
            WebtoonScrollToPageRequested?.Invoke(this, _session.PageIndex);
        }

        QueueItemSettingsSave();
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void SetReadingDirection(ReadingDirection direction)
    {
        if (_closed)
        {
            return;
        }

        if (direction == ReadingDirection.TopToBottom)
        {
            SetReadingMode(ReadingMode.Webtoon);
            return;
        }

        _lastHorizontalDirection = direction;
        bool wasWebtoon = _session.ReadingMode == ReadingMode.Webtoon;
        _session.SetReadingDirection(direction);
        ReadingDirection = _session.ReadingDirection;

        if (wasWebtoon)
        {
            ReadingMode restoredMode = _lastNonWebtoonMode != ReadingMode.Webtoon
                ? _lastNonWebtoonMode
                : ReadingMode.SinglePage;
            _session.SetReadingMode(restoredMode);
            ReadingMode = _session.ReadingMode;
            SyncSessionProperties();
            NavigationResetRequested?.Invoke(this, EventArgs.Empty);
            _ = LoadVisiblePagesAsync();
        }
        else
        {
            SyncSessionProperties();
            RenderInvalidated?.Invoke(this, EventArgs.Empty);
        }

        QueueItemSettingsSave();
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ToggleOffsetFirstPage()
    {
        if (_closed)
        {
            return;
        }

        _session.SetOffsetFirstPage(!_session.OffsetFirstPage);
        OffsetFirstPage = _session.OffsetFirstPage;
        SyncSessionProperties();
        _ = LoadVisiblePagesAsync();
        QueueItemSettingsSave();
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void SetFitMode(FitMode fitMode)
    {
        if (_closed)
        {
            return;
        }

        _session.SetFitMode(fitMode);
        FitMode = _session.FitMode;
        NavigationResetRequested?.Invoke(this, EventArgs.Empty);
        QueueItemSettingsSave();
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void SetBackgroundTone(ReaderBackgroundTone tone)
    {
        BackgroundTone = tone;
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_closed)
            {
                return;
            }

            IsHudAutoHideEnabled = settings.IsHudAutoHideEnabled;
            if (_isOnlinePixivStream)
            {
                _forwardPreloadNextPages = PixivPreloadWindowCalculator.ClampPreloadCount(settings.PixivPreloadNextPages);
            }
        });
    }

    private void OnColorFilterValueChanged()
    {
        if (_isInitializingSettings || _closed)
        {
            return;
        }

        _colorFilterMatrix = ColorFilterMatrixBuilder.BuildMatrix(BuildColorFilterSettings());
        OnPropertyChanged(nameof(HasActiveColorFilter));
        RenderInvalidated?.Invoke(this, EventArgs.Empty);
        QueueItemSettingsSave();
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    private ReaderColorFilterSettings BuildColorFilterSettings() => new(
        IsGrayscale: IsGrayscaleFilter,
        Brightness: BrightnessFilter,
        Saturation: SaturationFilter,
        Contrast: ContrastFilter,
        Sepia: SepiaFilter,
        Hue: HueFilter);

    private static FitMode ToLayoutFitMode(ReaderFitPreference pref) => pref switch
    {
        ReaderFitPreference.FitWidth => FitMode.FitWidth,
        ReaderFitPreference.FitPage => FitMode.FitPage,
        ReaderFitPreference.Original => FitMode.Original,
        _ => FitMode.FitHeight
    };

    private static ReaderFitPreference FromLayoutFitMode(FitMode mode) => mode switch
    {
        FitMode.FitWidth => ReaderFitPreference.FitWidth,
        FitMode.FitPage => ReaderFitPreference.FitPage,
        FitMode.Original => ReaderFitPreference.Original,
        _ => ReaderFitPreference.FitHeight
    };

    private static string FormatSignedPercent(double value)
    {
        int rounded = (int)Math.Round(value);
        return rounded > 0
            ? $"+{rounded.ToString(CultureInfo.InvariantCulture)}%"
            : $"{rounded.ToString(CultureInfo.InvariantCulture)}%";
    }
}
