using Avalonia;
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
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace().AfterSetup(builder =>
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
