using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.Services;
using Miharu.Desktop.Views;

namespace Miharu.Desktop;

public partial class App : Application
{
    private SettingsWindow? _settingsWindow;

    public AppServices? Services { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Dispatcher.UIThread.UnhandledException += OnDispatcherUnhandledException;

        GlassSurface.SetStartupGlassDeferral(true);

        Services = new AppServices();
        Services.ThemeService.Attach(this);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainWindow = new MainWindow
            {
                DataContext = Services.MainWindowViewModel
            };

            mainWindow.Opened += (_, _) =>
                Dispatcher.UIThread.Post(
                    () => GlassSurface.SetStartupGlassDeferral(false),
                    DispatcherPriority.Background);

            Services.MainWindowViewModel.OpenSettingsRequested += (_, _) =>
                OpenOrFocusSettingsWindow(Services);

            mainWindow.Closed += (_, _) =>
            {
                if (_settingsWindow is not null)
                {
                    _settingsWindow.Close();
                    _settingsWindow = null;
                }
            };

            Services.FolderPickerService.Attach(() => mainWindow);
            desktop.MainWindow = mainWindow;
            desktop.Exit += (_, _) =>
            {
                Dispatcher.UIThread.UnhandledException -= OnDispatcherUnhandledException;
                Services.Dispose();
            };

            _ = InitializeBackendAsync(Services);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OpenOrFocusSettingsWindow(AppServices services)
    {
        if (_settingsWindow is not null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }

            _settingsWindow.Activate();
            return;
        }

        var settingsWindow = new SettingsWindow
        {
            DataContext = services.SettingsWindowViewModel
        };

        settingsWindow.Closed += (_, _) =>
        {
            if (ReferenceEquals(_settingsWindow, settingsWindow))
            {
                _settingsWindow = null;
                services.FolderPickerService.AttachSecondary(null);
            }
        };

        _settingsWindow = settingsWindow;
        services.FolderPickerService.AttachSecondary(() => _settingsWindow);
        settingsWindow.Show();
        settingsWindow.Activate();
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        CrashLogger.LogException("Dispatcher.UIThread.UnhandledException", e.Exception);
    }

    private static async Task InitializeBackendAsync(AppServices services)
    {
        try
        {
            await services.InitializeAsync().ConfigureAwait(false);
            Dispatcher.UIThread.Post(services.MainWindowViewModel.NotifyDatabaseReady);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("App.InitializeBackendAsync", ex);
            Dispatcher.UIThread.Post(() => services.MainWindowViewModel.NotifyDatabaseError(ex.Message));
        }
    }
}
