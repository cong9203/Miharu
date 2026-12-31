using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.Services;

namespace Miharu.Desktop;

public partial class App : Application
{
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

            if (Services.SettingsService.Current.StartMaximized)
            {
                mainWindow.WindowState = WindowState.Maximized;
            }

            mainWindow.Opened += (_, _) =>
                Dispatcher.UIThread.Post(
                    () => GlassSurface.SetStartupGlassDeferral(false),
                    DispatcherPriority.Background);

            Services.FolderPickerService.Attach(() => mainWindow);
            desktop.MainWindow = mainWindow;

            if (Program.StartupArguments.Count > 0)
            {
                Services.MainWindowViewModel.SetPendingStartupArguments(Program.StartupArguments);
            }

            SingleInstanceCoordinator? singleInstance = Program.SingleInstance;
            Action<IReadOnlyList<string>>? ipcHandler = null;
            if (singleInstance is not null)
            {
                ipcHandler = receivedArgs => Dispatcher.UIThread.Post(() =>
                {
                    Win32WindowAnimationHelper.BringToForeground(mainWindow);
                    if (receivedArgs.Count > 0)
                    {
                        Services.MainWindowViewModel.HandleExternalArguments(receivedArgs);
                    }
                });

                singleInstance.ArgumentsReceived += ipcHandler;
                singleInstance.StartServer();
            }

            desktop.Exit += (_, _) =>
            {
                if (singleInstance is not null && ipcHandler is not null)
                {
                    singleInstance.ArgumentsReceived -= ipcHandler;
                }

                Dispatcher.UIThread.UnhandledException -= OnDispatcherUnhandledException;
                Services.Dispose();
            };

            _ = InitializeBackendAsync(Services);
        }

        base.OnFrameworkInitializationCompleted();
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
