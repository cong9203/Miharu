using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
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
        Services = new AppServices();
        Services.ThemeService.Attach(this);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
            {
                DataContext = Services.MainWindowViewModel
            };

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
