using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using NFADesk.ViewModels;
using NFADesk.Views;

namespace NFADesk;

public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow(new MainViewModel());
            desktop.MainWindow = window;
            desktop.ShutdownRequested += (_, args) => args.Cancel = !window.CanClose();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
