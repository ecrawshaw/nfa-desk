using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using NFADesk.ViewModels;
using static NFADesk.Views.FilingControls;

namespace NFADesk.Views;

internal sealed class UpdatePane : UserControl
{
    private sealed record UpdateInfo(string Current, string Latest, bool Newer, string Notes, string[] Blockers, string Kind);
    private sealed record Updated(string Version, bool Packages, bool ServerApi);

    private readonly MainViewModel model;
    private readonly TextBlock version = ViewParts.Text("Checking…");
    private readonly StackPanel details = Stack(10);
    private readonly SelectableTextBlock error = Label(null, ErrorBrush);
    private readonly Button check;
    private UpdateInfo? info;
    private Updated? done;
    private string? failure;
    private bool busy;
    private bool closed;

    public UpdatePane(MainViewModel model)
    {
        this.model = model;
        check = ViewParts.Button("Check now", () => _ = LoadAsync(true));
        var header = new DockPanel();
        DockPanel.SetDock(check, Dock.Right);
        version.VerticalAlignment = VerticalAlignment.Center;
        header.Children.AddRange([check, version]);
        Content = Scroll(Stack(10, header, details, error));
        AttachedToVisualTree += (_, _) => _ = LoadAsync(false);
        DetachedFromVisualTree += (_, _) => closed = true;
        Render();
    }

    private async Task LoadAsync(bool force)
    {
        if (busy || closed) return;
        busy = true;
        failure = null;
        Render();
        try { info = await model.EngineAsync<UpdateInfo>("update_info", new { Force = force }); }
        catch (Exception ex) { failure = ex.Message; }
        busy = false;
        if (!closed) Render();
    }

    private async Task ConfirmUpdateAsync()
    {
        if (busy || info is not { Newer: true, Blockers.Length: 0 } available || TopLevel.GetTopLevel(this) is not Window owner) return;
        busy = true;
        Render();
        var confirmed = await ViewParts.ConfirmAsync(owner, $"Update to {available.Latest}?", "", "Cancel", "Update");
        if (!confirmed || closed)
        {
            busy = false;
            if (!closed) Render();
            return;
        }
        failure = null;
        Render();
        try
        {
            done = await model.EngineAsync<Updated>("update_apply");
            _ = model.LoadOverviewAsync();
        }
        catch (Exception ex) { failure = ex.Message; }
        busy = false;
        if (!closed) Render();
    }

    private void Render()
    {
        version.Text = info is null ? "Checking…" :
            $"You have {info.Current}" + (info.Latest.Length == 0 ? "" : $", newest is {info.Latest}");
        check.Content = busy ? "Asking GitHub…" : "Check now";
        check.IsEnabled = !busy;
        details.Children.Clear();

        if (info is { Newer: true } available && done is null)
        {
            details.Children.Add(Card(new ScrollViewer { Content = Label(available.Notes), MaxHeight = 220 }));
            foreach (var blocker in available.Blockers) details.Children.Add(Label($"Not now: {blocker}", WarningBrush));
            details.Children.Add(Secondary("Your settings, inventory, templates and filing records (data, forms, out) aren't touched."
                + (available.Kind == "git" ? " This folder was set up with Git: git moves it to the released version."
                    : " Replaced files are kept in .update-backup."), 12));
            var update = ViewParts.Button($"Update to {available.Latest}…", () => _ = ConfirmUpdateAsync(), accent: true);
            update.IsEnabled = !busy && available.Blockers.Length == 0;
            details.Children.Add(update);
        }
        else if (info is { Latest.Length: > 0 } && done is null)
            details.Children.Add(Label("You have the newest version.", SuccessBrush));
        else if (info is { Latest.Length: 0 })
            details.Children.Add(Label("Couldn't ask GitHub for the newest version (offline?). Try again later.", WarningBrush));

        if (done is { } updated)
        {
            details.Children.Add(Label($"Updated to {updated.Version}."
                + (updated.Packages ? " Python packages and Chromium were updated too." : ""), SuccessBrush));
            if (updated.ServerApi)
                details.Children.Add(Label("Your inventory server needs this update too (see server/README.md).", WarningBrush));
            details.Children.Add(Secondary("The Windows app itself is separate: rebuild it from windows/ if the release notes mention it.", 12));
        }
        ShowText(error, failure);
    }
}
