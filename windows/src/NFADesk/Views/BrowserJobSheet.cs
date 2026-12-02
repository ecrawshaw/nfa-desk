using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NFADesk.Core;
using NFADesk.ViewModels;

namespace NFADesk.Views;

public sealed class BrowserJobSheet : UserControl
{
    public static string Title(BrowserJobMode mode) => mode switch
    {
        BrowserJobMode.Practice => "Practice run (nothing is submitted)",
        BrowserJobMode.Approvals => "Check approvals",
        _ => "Make CLEO packets"
    };

    private const string Blocked = "Finish the classic helper session first.";
    private readonly MainViewModel model;
    private readonly BrowserJobSelection selection;
    private readonly Action dismiss;
    private readonly Button start;
    private readonly TextBlock error = RunParts.Text(null, color: RunParts.Red);
    private readonly ContentControl intro = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly DispatcherTimer armDelay = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool armed;
    private string? startError;

    public BrowserJobSheet(MainViewModel model, BrowserJobMode mode, Action dismiss)
    {
        this.model = model;
        this.dismiss = dismiss;
        selection = new BrowserJobSelection(mode, model.Snapshot.Items, model.JobPreselect);
        start = RunParts.Button(selection.StartLabel, Start, accent: true);
        start.IsEnabled = false;
        var cancel = RunParts.Button("Cancel", dismiss);
        cancel.IsCancel = true;
        var header = RunParts.Text(Title(mode), 22, true);
        intro.Content = Intro();
        var content = RunParts.Scroll(RunParts.Stack(16, intro, error));
        content.Margin = new Thickness(0, 16);
        var footer = RunParts.Right(cancel, start);
        cancel.HorizontalAlignment = HorizontalAlignment.Left;
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(24), Children = { header, footer, content } };
        armDelay.Tick += (_, _) =>
        {
            armDelay.Stop();
            armed = true;
            Update();
        };
        Update();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        model.PropertyChanged += ModelChanged;
        armDelay.Start();
        Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        model.PropertyChanged -= ModelChanged;
        armDelay.Stop();
        armed = false;
        base.OnDetachedFromVisualTree(e);
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Snapshot) && selection.Mode != BrowserJobMode.Approvals)
        {
            selection.UpdateItems(model.Snapshot.Items);
            intro.Content = Intro();
            Update();
        }
        if (e.PropertyName is nameof(MainViewModel.Running) or nameof(MainViewModel.Workspace) or nameof(MainViewModel.ActiveRun))
            Update();
    }

    private Control Intro() => selection.Mode switch
    {
        BrowserJobMode.Practice => PracticeIntro(),
        BrowserJobMode.Approvals => RunParts.Card(RunParts.Text(
            "Reads your approved Form 1s on eForms. Read-only: it only clicks Search, View Form, View PDF and Go Home. Each PDF is saved to out/approved/, and suppressors are checked against your records by serial (caliber, overall length). SBRs, SBSs and other types go in their own list. The first run fetches every approved form (roughly 10-20 seconds each); later runs only fetch new approvals. It also looks at forms still in process (so ones you filed by hand can be recorded as filed) and for disapproved and returned ones. Before recording anything it didn't file itself, it asks."),
            background: RunParts.BlueTint),
        _ => PacketsIntro()
    };

    private Control PracticeIntro()
    {
        var content = RunParts.Stack(16, RunParts.Card(RunParts.Text(
            """Fills this Form 1 in eForms the same way as filing, including the read-back check, then STOPS: it never ticks the certification or clicks Sign & Submit. The item stays queued; the draft stays in your eForms dashboard (delete it there, or it's deleted after 90 days). It clicks "I affirm" for you."""),
            background: RunParts.GreenTint));
        if (selection.Queued.Count == 0)
        {
            content.Children.Add(RunParts.Text("Nothing queued: add a suppressor first (a test serial is fine; it is never submitted).", quiet: true));
            return content;
        }

        var picker = new ComboBox { MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var item in selection.Queued)
        {
            var option = new ComboBoxItem { Content = $"{item.Serial}  (caliber {item.Caliber})", Tag = item.Serial };
            picker.Items.Add(option);
            if (item.Serial == selection.PracticeSerial) picker.SelectedItem = option;
        }
        picker.SelectionChanged += (_, _) =>
        {
            selection.PracticeSerial = (picker.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
            Update();
        };
        Avalonia.Automation.AutomationProperties.SetName(picker, "Practice with");
        content.Children.Add(ViewParts.Row(RunParts.Text("Practice with"), picker));
        return content;
    }

    private Control PacketsIntro()
    {
        var content = RunParts.Stack(16, RunParts.Card(RunParts.Text(
            "One PDF to mail per CLEO for these filed forms: a cover page, then each form's Form 1 CLEO copy and 5320.23 CLEO copy. The 5320.23 CLEO copies are re-stamped with each filed date. A Form 1 CLEO copy that isn't saved yet comes from eForms (read-only), while the form is still in process."),
            background: RunParts.BlueTint));
        if (selection.Filed.Count == 0)
        {
            content.Children.Add(RunParts.Text("Nothing is filed and waiting at ATF.", quiet: true));
            return content;
        }

        var rows = RunParts.Stack(4);
        foreach (var item in selection.Filed)
        {
            var serial = RunParts.Text(item.Serial, mono: true);
            serial.Width = 150;
            var status = RunParts.Card(RunParts.Text(item.PipelineStatus, 12,
                color: item.Status == "filed" ? RunParts.Orange : RunParts.Red), 4);
            var check = new CheckBox
            {
                IsChecked = selection.Picked.Contains(item.Serial),
                Content = ViewParts.Row(serial, RunParts.Text($"caliber {item.Caliber}"), status)
            };
            Avalonia.Automation.AutomationProperties.SetName(check, $"{item.Serial}, caliber {item.Caliber}, {item.PipelineStatus}");
            check.IsCheckedChanged += (_, _) =>
            {
                if (check.IsChecked == true) selection.Picked.Add(item.Serial);
                else selection.Picked.Remove(item.Serial);
                Update();
            };
            rows.Children.Add(check);
        }

        var list = RunParts.Scroll(rows);
        list.Height = 230;
        var fetch = new CheckBox
        {
            IsChecked = selection.Fetch,
            Content = RunParts.Text("Get missing Form 1 CLEO copies from eForms (opens the browser; read-only)")
        };
        fetch.IsCheckedChanged += (_, _) => { selection.Fetch = fetch.IsChecked == true; Update(); };
        content.Children.Add(list);
        content.Children.Add(fetch);
        return content;
    }

    private BrowserJobSelection.Request? Prepare() =>
        selection.Prepare(armed, model.Running, model.Workspace is not null, model.ActiveRun is not null);

    private void Update()
    {
        start.Content = selection.StartLabel;
        start.IsEnabled = Prepare() is not null;
        error.Text = model.Running ? Blocked : startError;
        error.IsVisible = error.Text is not null;
    }

    private void Start()
    {
        if (Prepare() is not { } request) return;
        if (model.BeginRun(request.Kind, request.Serials, request.Payload)) dismiss();
        else
        {
            startError = Blocked;
            Update();
        }
    }
}
