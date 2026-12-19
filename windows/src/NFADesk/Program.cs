using Avalonia;
using Avalonia.Media;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using NFADesk.Core;
using NFADesk.ViewModels;

namespace NFADesk;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var crashLog = new CrashLog(Platform.Current.CrashLogPath);
        AppDomain.CurrentDomain.UnhandledException += crashLog.OnUnhandledException;
        TaskScheduler.UnobservedTaskException += crashLog.OnUnobservedTaskException;
        AppBuilder.Configure<App>().UsePlatformDetect()
            // Linux: the window class matches StartupWMClass in nfa-desk.desktop, so docks show the app's icon.
            .With(new X11PlatformOptions { WmClass = "nfa-desk" })
            .WithInterFont()
            // Linux: Avalonia's default font depends on the distribution (often a serif face), so use the bundled Inter.
            .With(OperatingSystem.IsLinux() ? new FontManagerOptions { DefaultFamilyName = "avares://Avalonia.Fonts.Inter/Assets#Inter" } : new FontManagerOptions())
            .LogToTrace().AfterSetup(builder =>
        {
            Dispatcher.UIThread.UnhandledException += (_, args) =>
            {
                crashLog.OnDispatcherException(Dispatcher.UIThread, args);
                Dispatcher.UIThread.Post(() =>
                {
                    if (builder.Instance?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop &&
                        desktop.MainWindow?.DataContext is MainViewModel model)
                        model.Error = CrashLog.Notice;
                });
            };
        }).StartWithClassicDesktopLifetime(args);
    }
}
