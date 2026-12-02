using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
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
        Content = Layout(header, body, Footer(Secondary("Nothing here opens eForms.", 12), settings, CloseButton("Done", isDefault: true)));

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
                var (icon, color) = check.Level switch
                {
                    "ok" => ("✓", SuccessBrush),
                    "warn" => ("⚠", WarningBrush),
                    _ => ("×", ErrorBrush)
                };
                var row = new Grid { ColumnDefinitions = new("20,*"), ColumnSpacing = 8, Margin = new Thickness(4) };
                var text = Stack(2, ViewParts.Text(check.Label, strong: true));
                if (!string.IsNullOrEmpty(check.Detail)) text.Children.Add(Label(check.Detail, size: 13));
                AddRow(row, Label(icon, color, 17), text);
                list.Children.Add(row);
            }
            body.Content = Scroll(list);
        }
        catch (Exception ex)
        {
            if (!closed) body.Content = Label(ex.Message, ErrorBrush);
        }
    }
}
