using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiquidGlassAvaloniaUI;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;

namespace Miharu.Desktop.ViewModels;

// TODO: Temporary glass & ambient tuner — remove once values are finalized.
/// <summary>
/// ViewModel for the temporary, removable Liquid Glass and Ambient Tint parameter tuning drawer.
/// Drives <see cref="GlassTuningOptions.Shared"/> and <see cref="ThemeService"/> in real time.
/// </summary>
public sealed partial class GlassTunerViewModel : ObservableObject, IDisposable
{
    private readonly ThemeService _themeService;
    private Func<string, Task>? _copyToClipboardAsync;
    private bool _isSyncing;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _isAmbientTintEnabled = true;

    [ObservableProperty]
    private double _ambientTintOpacity = 0.10;

    [ObservableProperty]
    private string _copyButtonLabel = "Copy Values";

    public GlassTunerViewModel(ThemeService themeService)
    {
        ArgumentNullException.ThrowIfNull(themeService);
        _themeService = themeService;

        Presets =
        [
            LiquidGlassPreset.Subtle,
            LiquidGlassPreset.Regular,
            LiquidGlassPreset.Frosted,
            LiquidGlassPreset.Dark,
            LiquidGlassPreset.Clear,
            LiquidGlassPreset.Lens
        ];

        SyncAmbientTintFromThemeService();
        _themeService.ThemeChanged += OnThemeChanged;
    }

    public GlassTuningOptions Options => GlassTuningOptions.Shared;

    public IReadOnlyList<LiquidGlassPreset> Presets { get; }

    public void AttachClipboard(Func<string, Task> copyToClipboardAsync)
    {
        _copyToClipboardAsync = copyToClipboardAsync;
    }

    public void Dispose()
    {
        _themeService.ThemeChanged -= OnThemeChanged;
    }

    partial void OnIsAmbientTintEnabledChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _themeService.SetAmbientTintEnabled(value);
    }

    partial void OnAmbientTintOpacityChanged(double value)
    {
        if (_isSyncing)
        {
            return;
        }

        _themeService.SetAmbientTintOpacity(value);
    }

    [RelayCommand]
    private void ToggleOpen() => IsOpen = !IsOpen;

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void ResetDefaults()
    {
        Options.ResetToDefaults(_themeService.IsDarkTheme);
        _themeService.ResetAmbientTintDefaults();
        CopyButtonLabel = "Copy Values";
    }

    [RelayCommand]
    private void ApplyQuickTint(string hex)
    {
        if (!string.IsNullOrWhiteSpace(hex))
        {
            Options.TintHex = hex;
        }
    }

    [RelayCommand]
    private void ApplyAccentTint()
    {
        string hex = _themeService.GlobalAccentHex.TrimStart('#');
        if (hex.Length == 6)
        {
            Options.TintHex = $"#24{hex}";
        }
    }

    [RelayCommand]
    private async Task CopyValuesAsync()
    {
        string xaml = Options.FormatAsXaml(IsAmbientTintEnabled, AmbientTintOpacity);
        if (_copyToClipboardAsync is not null)
        {
            await _copyToClipboardAsync(xaml).ConfigureAwait(true);
            CopyButtonLabel = "Copied!";

            _ = Task.Run(async () =>
            {
                await Task.Delay(1800).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() => CopyButtonLabel = "Copy Values");
            });
        }
    }

    private void OnThemeChanged(object? sender, EventArgs e) => SyncAmbientTintFromThemeService();

    private void SyncAmbientTintFromThemeService()
    {
        _isSyncing = true;
        try
        {
            IsAmbientTintEnabled = _themeService.IsAmbientTintEnabled;
            AmbientTintOpacity = _themeService.AmbientTintOpacity;
        }
        finally
        {
            _isSyncing = false;
        }
    }
}
