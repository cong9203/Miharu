using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiquidGlassAvaloniaUI;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;

namespace Miharu.Desktop.ViewModels;

// TODO: Temporary glass tuner — remove once values are finalized.
/// <summary>
/// ViewModel for the temporary, removable Liquid Glass parameter tuning drawer.
/// Drives <see cref="GlassTuningOptions.Shared"/> so every <see cref="GlassSurface"/> updates live.
/// </summary>
public sealed partial class GlassTunerViewModel : ObservableObject
{
    private readonly ThemeService _themeService;
    private Func<string, Task>? _copyToClipboardAsync;

    [ObservableProperty]
    private bool _isOpen;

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
    }

    public GlassTuningOptions Options => GlassTuningOptions.Shared;

    public IReadOnlyList<LiquidGlassPreset> Presets { get; }

    public void AttachClipboard(Func<string, Task> copyToClipboardAsync)
    {
        _copyToClipboardAsync = copyToClipboardAsync;
    }

    [RelayCommand]
    private void ToggleOpen() => IsOpen = !IsOpen;

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void ResetDefaults()
    {
        Options.ResetToDefaults(_themeService.IsDarkTheme);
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
        string xaml = Options.FormatAsXaml();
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
}
