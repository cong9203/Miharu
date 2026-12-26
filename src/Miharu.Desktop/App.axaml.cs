using Avalonia;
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
        GlassSurface.SetStartupGlassDeferral(true);

        Services = new AppServices();
        Services.ThemeService.Attach(this);
        GlassTuningOptions.Shared.ApplyThemeDefaultsIfUnmodified(Services.ThemeService.IsDarkTheme);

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

            Services.FolderPickerService.Attach(() => mainWindow);
            desktop.MainWindow = mainWindow;
            desktop.Exit += (_, _) => Services.Dispose();

            _ = InitializeBackendAsync(Services);
        }

        base.OnFrameworkInitializationCompleted();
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
            Dispatcher.UIThread.Post(() => services.MainWindowViewModel.NotifyDatabaseError(ex.Message));
        }
    }
}
