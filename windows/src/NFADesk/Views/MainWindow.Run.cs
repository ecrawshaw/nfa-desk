using Avalonia.Controls;
using NFADesk.Core;
using NFADesk.ViewModels;

namespace NFADesk.Views;

public sealed partial class MainWindow
{
    private RunModeView CreateRunView(ActiveRun run) =>
        new(run, model.Snapshot.Items, model.EndRun, model.OpenPath, model.RevealPath);

    private void ShowBrowserJobSheet(BrowserJobMode mode)
    {
        void Dismissed()
        {
            model.JobPreselect = [];
            model.BrowserJob = null;
        }

        if (sheet is not null) { Dismissed(); return; }
        var window = new Window
        {
            Title = BrowserJobSheet.Title(mode), Width = 830, Height = 680, MinWidth = 500, MinHeight = 360,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        window.Content = new BrowserJobSheet(model, mode, window.Close);
        sheet = window;
        window.Closed += (_, _) => { sheet = null; Dismissed(); };
        _ = window.ShowDialog(this);
    }
}
