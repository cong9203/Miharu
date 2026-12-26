using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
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
public sealed partial class SettingsSectionViewModel : SectionViewModelBase, IDisposable
{
    private readonly ThemeService _themeService;
    private readonly LibraryOrchestrator _orchestrator;
    private readonly IFolderPickerService _folderPicker;
    private readonly AppUpdateService _updateService;
    private bool _isSyncing;

    [ObservableProperty]
    private ThemePreference _selectedThemePreference;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled;

    [ObservableProperty]
    private string _databaseStatus = "Initializing SQLite database...";

    [ObservableProperty]
    private bool _hasLibraryRoots;

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private bool _isCheckingUpdates;

    [ObservableProperty]
    private bool _isInstallingUpdate;

    [ObservableProperty]
    private bool _hasPendingUpdate;

    [ObservableProperty]
    private string _updateStatusText = string.Empty;

    public SettingsSectionViewModel(
        ThemeService themeService,
        DefaultDatabasePathProvider databasePathProvider,
        LibraryOrchestrator orchestrator,
        IFolderPickerService folderPicker,
        AppUpdateService updateService)
        : base(
            NavSection.Settings,
            "Settings",
            "Appearance, Internal Floating Glass, library folders, updates, and local storage preferences.")
    {
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(databasePathProvider);
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(folderPicker);
        ArgumentNullException.ThrowIfNull(updateService);

        _themeService = themeService;
        _orchestrator = orchestrator;
        _folderPicker = folderPicker;
        _updateService = updateService;
        StorageModeLabel = databasePathProvider.Mode.ToString();
        DatabasePathLabel = databasePathProvider.DatabasePath;
        AppVersionLabel = updateService.CurrentVersionLabel;
        _updateStatusText = updateService.IsInstalled
            ? "Check GitHub Releases for newer versions."
            : "Unpacked/development build (auto-updates activate in installed releases).";

        ThemePreferences = [ThemePreference.System, ThemePreference.Light, ThemePreference.Dark];
        AccentSwatches = ThemeService.AccentPresets
            .Select(preset => new AccentSwatchViewModel(
                preset,
                string.Equals(preset.Hex, _themeService.GlobalAccentHex, StringComparison.OrdinalIgnoreCase),
                new RelayCommand(() => SelectAccent(preset.Hex))))
            .ToArray();

        SyncFromThemeService();
        _themeService.ThemeChanged += OnThemeChanged;
        _orchestrator.ScanStateChanged += OnScanStateChanged;
    }

    public IReadOnlyList<ThemePreference> ThemePreferences { get; }

    public IReadOnlyList<AccentSwatchViewModel> AccentSwatches { get; }

    public ObservableCollection<LibraryRootItemViewModel> LibraryRoots { get; } = [];

    public bool HasNoLibraryRoots => !HasLibraryRoots;

    public string StorageModeLabel { get; }

    public string DatabasePathLabel { get; }

    public string AppVersionLabel { get; }

    public bool CanInstallUpdate => HasPendingUpdate && !IsInstallingUpdate;

    partial void OnHasLibraryRootsChanged(bool value)
    {
        OnPropertyChanged(nameof(HasNoLibraryRoots));
        RefreshLibraryCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsScanningChanged(bool value) => RefreshLibraryCommand.NotifyCanExecuteChanged();

    partial void OnIsCheckingUpdatesChanged(bool value) => CheckForUpdatesCommand.NotifyCanExecuteChanged();

    partial void OnIsInstallingUpdateChanged(bool value)
    {
        OnPropertyChanged(nameof(CanInstallUpdate));
        CheckForUpdatesCommand.NotifyCanExecuteChanged();
        InstallUpdateCommand.NotifyCanExecuteChanged();
    }

    partial void OnHasPendingUpdateChanged(bool value)
    {
        OnPropertyChanged(nameof(CanInstallUpdate));
        InstallUpdateCommand.NotifyCanExecuteChanged();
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

    [RelayCommand(CanExecute = nameof(CanCheckForUpdates))]
    private async Task CheckForUpdatesAsync()
    {
        IsCheckingUpdates = true;
        UpdateStatusText = "Checking for updates...";
        try
        {
            UpdateCheckResult result = await _updateService.CheckForUpdatesAsync().ConfigureAwait(true);
            HasPendingUpdate = result.IsUpdateAvailable;
            UpdateStatusText = result.StatusMessage;
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    private bool CanCheckForUpdates() => !IsCheckingUpdates && !IsInstallingUpdate;

    [RelayCommand(CanExecute = nameof(CanInstallUpdate))]
    private async Task InstallUpdateAsync()
    {
        IsInstallingUpdate = true;
        UpdateStatusText = "Downloading update...";
        try
        {
            await _updateService.DownloadAndApplyUpdateAsync(
                percent => Dispatcher.UIThread.Post(() => UpdateStatusText = $"Downloading update... {percent}%"))
                .ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            UpdateStatusText = AppUpdateService.FormatUpdateError(ex);
            IsInstallingUpdate = false;
        }
    }

    public void Dispose()
    {
        _themeService.ThemeChanged -= OnThemeChanged;
        _orchestrator.ScanStateChanged -= OnScanStateChanged;
    }

    private void OnThemeChanged(object? sender, EventArgs e) => SyncFromThemeService();

    private void OnScanStateChanged(object? sender, LibraryScanStateChangedEventArgs e) =>
        Dispatcher.UIThread.Post(() => IsScanning = e.IsScanning);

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
