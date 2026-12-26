using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Infrastructure.Persistence;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Represents a selectable global accent swatch in Settings.
/// </summary>
public sealed partial class AccentSwatchViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public AccentSwatchViewModel(AccentPreset preset, bool isSelected, IRelayCommand selectCommand)
    {
        Name = preset.Name;
        Hex = preset.Hex;
        SwatchBrush = new SolidColorBrush(Color.Parse(preset.Hex));
        SelectCommand = selectCommand;
        _isSelected = isSelected;
    }

    public string Name { get; }

    public string Hex { get; }

    public IBrush SwatchBrush { get; }

    public IRelayCommand SelectCommand { get; }
}

/// <summary>
/// ViewModel for the Settings section, exposing live controls for Theme Mode, Adaptive Accent Color,
/// Internal Floating Glass transparency, and local storage status.
/// </summary>
public sealed partial class SettingsSectionViewModel : SectionViewModelBase
{
    private readonly ThemeService _themeService;
    private bool _isSyncing;

    [ObservableProperty]
    private ThemePreference _selectedThemePreference;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled;

    [ObservableProperty]
    private string _databaseStatus = "Initializing SQLite database...";

    public SettingsSectionViewModel(ThemeService themeService, DefaultDatabasePathProvider databasePathProvider)
        : base(
            NavSection.Settings,
            "Settings",
            "Appearance, Internal Floating Glass, and local storage preferences.")
    {
        _themeService = themeService;
        StorageModeLabel = databasePathProvider.Mode.ToString();
        DatabasePathLabel = databasePathProvider.DatabasePath;

        ThemePreferences = [ThemePreference.System, ThemePreference.Light, ThemePreference.Dark];
        AccentSwatches = ThemeService.AccentPresets
            .Select(preset => new AccentSwatchViewModel(
                preset,
                string.Equals(preset.Hex, _themeService.GlobalAccentHex, StringComparison.OrdinalIgnoreCase),
                new RelayCommand(() => SelectAccent(preset.Hex))))
            .ToArray();

        SyncFromThemeService();
        _themeService.ThemeChanged += (_, _) => SyncFromThemeService();
    }

    public IReadOnlyList<ThemePreference> ThemePreferences { get; }

    public IReadOnlyList<AccentSwatchViewModel> AccentSwatches { get; }

    public string StorageModeLabel { get; }

    public string DatabasePathLabel { get; }

    partial void OnSelectedThemePreferenceChanged(ThemePreference value)
    {
        if (_isSyncing)
        {
            return;
        }

        _themeService.SetThemePreference(value);
    }

    partial void OnIsGlassTransparencyEnabledChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _themeService.SetGlassTransparencyEnabled(value);
    }

    [RelayCommand]
    private void SelectAccent(string hex)
    {
        _themeService.SetGlobalAccent(hex);
    }

    public void UpdateDatabaseStatus(string status) => DatabaseStatus = status;

    private void SyncFromThemeService()
    {
        _isSyncing = true;
        try
        {
            SelectedThemePreference = _themeService.Preference;
            IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;

            foreach (AccentSwatchViewModel swatch in AccentSwatches)
            {
                swatch.IsSelected = string.Equals(
                    swatch.Hex,
                    _themeService.GlobalAccentHex,
                    StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            _isSyncing = false;
        }
    }
}
