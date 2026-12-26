// TODO: Temporary glass & ambient tuner — remove once values are finalized.
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Desktop.DesignSystem.Theme;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Temporary live tuning ViewModel for adjusting <c>GlassSurface</c> and Ambient Tint parameters
/// per active theme (Light / Dark) with Reset Defaults and Copy Values support.
/// </summary>
public sealed partial class GlassTunerViewModel : ObservableObject, IDisposable
{
    private readonly ThemeService _themeService;
    private readonly Action _close;
    private bool _isSyncing;
    private bool _disposed;

    [ObservableProperty]
    private string _activeThemeLabel = "Light Theme";

    [ObservableProperty]
    private double _blurRadius = 35.0;

    [ObservableProperty]
    private double _tintOpacity = 0.50;

    [ObservableProperty]
    private double _specularBorderOpacity = 1.0;

    [ObservableProperty]
    private double _hairlineBorderOpacity = 1.0;

    [ObservableProperty]
    private bool _isAmbientTintEnabled = true;

    [ObservableProperty]
    private double _ambientTintOpacity = 0.15;

    [ObservableProperty]
    private string _copyFeedbackText = string.Empty;

    public GlassTunerViewModel(ThemeService themeService, Action close)
    {
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(close);

        _themeService = themeService;
        _close = close;

        SyncFromThemeService();
        _themeService.ThemeChanged += OnThemeChanged;
    }

    public string BlurRadiusText => $"{BlurRadius.ToString("0", CultureInfo.InvariantCulture)} px";

    public string TintOpacityText => TintOpacity.ToString("0.00", CultureInfo.InvariantCulture);

    public string SpecularBorderOpacityText => SpecularBorderOpacity.ToString("0.00", CultureInfo.InvariantCulture);

    public string HairlineBorderOpacityText => HairlineBorderOpacity.ToString("0.00", CultureInfo.InvariantCulture);

    public string AmbientTintOpacityText => AmbientTintOpacity.ToString("0.00", CultureInfo.InvariantCulture);

    public bool HasCopyFeedback => !string.IsNullOrWhiteSpace(CopyFeedbackText);

    partial void OnBlurRadiusChanged(double value)
    {
        OnPropertyChanged(nameof(BlurRadiusText));
        PushToThemeService();
    }

    partial void OnTintOpacityChanged(double value)
    {
        OnPropertyChanged(nameof(TintOpacityText));
        PushToThemeService();
    }

    partial void OnSpecularBorderOpacityChanged(double value)
    {
        OnPropertyChanged(nameof(SpecularBorderOpacityText));
        PushToThemeService();
    }

    partial void OnHairlineBorderOpacityChanged(double value)
    {
        OnPropertyChanged(nameof(HairlineBorderOpacityText));
        PushToThemeService();
    }

    partial void OnIsAmbientTintEnabledChanged(bool value) => PushToThemeService();

    partial void OnAmbientTintOpacityChanged(double value)
    {
        OnPropertyChanged(nameof(AmbientTintOpacityText));
        PushToThemeService();
    }

    partial void OnCopyFeedbackTextChanged(string value) => OnPropertyChanged(nameof(HasCopyFeedback));

    public string BuildSnippet() => _themeService.BuildGlassTuningSnippet();

    public void NotifyCopied()
    {
        CopyFeedbackText = "Copied XAML tokens!";
    }

    [RelayCommand]
    private void ResetDefaults()
    {
        _themeService.ResetGlassTuningDefaults();
        CopyFeedbackText = string.Empty;
        SyncFromThemeService();
    }

    [RelayCommand]
    private void Close() => _close();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _themeService.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed)
            {
                SyncFromThemeService();
            }
        });
    }

    private void SyncFromThemeService()
    {
        _isSyncing = true;
        try
        {
            GlassTuningState state = _themeService.GetActiveGlassTuning();
            ActiveThemeLabel = _themeService.IsDarkTheme ? "Dark Theme" : "Light Theme";
            BlurRadius = state.BlurRadius;
            TintOpacity = state.TintOpacity;
            SpecularBorderOpacity = state.SpecularBorderOpacity;
            HairlineBorderOpacity = state.HairlineBorderOpacity;
            IsAmbientTintEnabled = state.IsAmbientTintEnabled;
            AmbientTintOpacity = state.AmbientTintOpacity;
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void PushToThemeService()
    {
        if (_isSyncing)
        {
            return;
        }

        CopyFeedbackText = string.Empty;
        _themeService.ApplyGlassTuning(new GlassTuningState(
            BlurRadius,
            TintOpacity,
            SpecularBorderOpacity,
            HairlineBorderOpacity,
            IsAmbientTintEnabled,
            AmbientTintOpacity));
    }
}
