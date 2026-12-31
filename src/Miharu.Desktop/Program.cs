using Avalonia;
using Miharu.Desktop.Services;
using Velopack;

namespace Miharu.Desktop;

internal static class Program
{
    public static IReadOnlyList<string> StartupArguments { get; private set; } = [];

    internal static SingleInstanceCoordinator? SingleInstance { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            CrashLogger.LogException(
                "AppDomain.UnhandledException",
                e.ExceptionObject as Exception,
                $"IsTerminating={e.IsTerminating}; RawObject={e.ExceptionObject?.GetType().FullName}");

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashLogger.LogException("TaskScheduler.UnobservedTaskException", e.Exception);
            e.SetObserved();
        };

        try
        {
            VelopackApp.Build().Run();

            using SingleInstanceCoordinator singleInstance = SingleInstanceCoordinator.AcquireOrForward(args);
            if (!singleInstance.IsPrimaryInstance)
            {
                return;
            }

            SingleInstance = singleInstance;
            StartupArguments = args;

            BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("Program.Main", ex, "Fatal unhandled exception in desktop lifetime.");
            throw;
        }
        finally
        {
            SingleInstance = null;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions
            {
                RenderingMode =
                [
                    Win32RenderingMode.AngleEgl,
                    Win32RenderingMode.Software
                ],
                CompositionMode =
                [
                    Win32CompositionMode.WinUIComposition,
                    Win32CompositionMode.DirectComposition,
                    Win32CompositionMode.RedirectionSurface
                ],
                DpiAwareness = Win32DpiAwareness.PerMonitorDpiAware
            })
            .With(new SkiaOptions
            {
                MaxGpuResourceSizeBytes = 256L * 1024 * 1024
            })
            .WithInterFont()
            .LogToTrace();
}
