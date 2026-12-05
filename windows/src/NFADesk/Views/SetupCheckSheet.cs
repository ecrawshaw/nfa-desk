using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using FluentAvalonia.UI.Controls;
using NFADesk.Core;
using NFADesk.ViewModels;
using static NFADesk.Views.FilingControls;

namespace NFADesk.Views;

public sealed class SetupCheckSheet : FilingSheet
{
    private readonly SelectableTextBlock status = Label(null, strong: true);
    private readonly ContentControl body = new() { Content = Loading("Checking your files, templates and browser…") };
    private readonly Button settings;
    private bool closed;

    public SetupCheckSheet(MainViewModel model) : base(model, 560, 520)
    {
        var header = new DockPanel();
        DockPanel.SetDock(status, Dock.Right);
        header.Children.AddRange([status, ViewParts.Text("Check setup", 22, true)]);
        settings = ViewParts.Button("Open Settings", () => _ = CloseThenAsync(() => Model.ShowSettings = true));
        settings.IsEnabled = !Model.Running;
        var done = CloseButton("Done", isDefault: true);
        done.Classes.Add("accent");
        Content = Layout(header, body, Footer(Secondary("Nothing here opens eForms.", 12), settings, done));

        AttachedToVisualTree += (_, _) =>
        {
            Model.PropertyChanged += ModelChanged;
            _ = RunChecksAsync();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            closed = true;
            Model.PropertyChanged -= ModelChanged;
        };
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainViewModel.Running)) settings.IsEnabled = !Model.Running;
    }

    private async Task RunChecksAsync()
    {
        var workspace = Model.Workspace;
        try
        {
            var checks = await Model.EngineAsync<SetupCheck[]>("check_setup");
            if (closed || Model.Workspace != workspace) return;
            Model.SetupChecks = checks;
            var fails = checks.Count(check => check.Level == "fail");
            status.Text = fails == 0 ? "Ready to file" : $"{fails} to fix";
            status.Foreground = fails == 0 ? SuccessBrush : ErrorBrush;
            var list = Stack(4);
            foreach (var check in checks)
            {
                var severity = check.Level switch
                {
                    "ok" => InfoBarSeverity.Success,
                    "warn" => InfoBarSeverity.Warning,
                    _ => InfoBarSeverity.Error
                };
                list.Children.Add(ViewParts.Notice(severity, check.Detail, check.Label));
            }
            body.Content = Scroll(list);
        }
        catch (Exception ex)
        {
            if (!closed) body.Content = ErrorNotice(ex.Message);
        }
    }
}
