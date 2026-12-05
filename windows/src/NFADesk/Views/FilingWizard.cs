using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using FluentAvalonia.UI.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using NFADesk.Core;
using NFADesk.ViewModels;
using static NFADesk.Views.FilingControls;

namespace NFADesk.Views;

public sealed class FilingWizard : FilingSheet
{
    private const string FinishClassic = "Finish the classic helper session first.";
    private readonly FilingReview review;
    private readonly string? workspace;
    private readonly TextBlock title = ViewParts.Text(null, 22, true);
    private readonly ContentControl body = new();
    private readonly InfoBar runningMessage = ViewParts.Notice(InfoBarSeverity.Warning, FinishClassic);
    private readonly InfoBar error = ErrorNotice();
    private readonly Button cancel;
    private readonly Button confirm;
    private FilePlan? displayedPlan;
    private bool? showingLoading;
    private bool acknowledged;
    private bool ssn;
    private string? startError;

    public FilingWizard(MainViewModel model) : this(model, model.FilingPreselect, model.FilingForce) { }

    internal FilingWizard(MainViewModel model, IReadOnlyList<string> preselected, bool force = false)
        : base(model, 830, 700)
    {
        workspace = model.Workspace;
        review = new(FilingReview.InitialSerials(preselected, model.Snapshot), force,
            (serials, force) => model.EngineAsync<FilePlan>("file_plan", new { Serials = serials, Force = force }));
        cancel = CloseButton();
        confirm = ViewParts.Button("Confirm and open the browser", Confirm, accent: true);
        confirm.IsDefault = false;
        var buttons = new DockPanel();
        DockPanel.SetDock(cancel, Dock.Left);
        confirm.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Children.AddRange([cancel, confirm]);
        Content = Layout(
            Stack(16, title, Secondary("Ready to file Form 1s. A final look before the browser opens."), new Separator()),
            body, Stack(8, runningMessage, error, buttons));

        review.Changed += Render;
        AttachedToVisualTree += (_, _) =>
        {
            Model.PropertyChanged += ModelChanged;
            _ = review.LoadAsync();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            Model.PropertyChanged -= ModelChanged;
            review.Invalidate();
        };
        Render();
    }

    protected override bool PreventClose => review.Loading;

    private bool CanConfirm => review.CanConfirm(Model.Running, workspace == Model.Workspace && Model.Ready,
        Model.ActiveRun is not null, acknowledged);

    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainViewModel.Workspace)) review.Invalidate();
        if (args.PropertyName is nameof(MainViewModel.Running) or nameof(MainViewModel.Ready) or nameof(MainViewModel.ActiveRun))
            Render();
    }

    private void Render()
    {
        title.Text = $"{(review.Force ? "Re-file" : "File")} {review.Count} Form {(review.Count == 1 ? "1" : "1s")}";
        if (showingLoading != review.Loading || displayedPlan != review.Plan)
        {
            showingLoading = review.Loading;
            displayedPlan = review.Plan;
            body.Content = review.Loading ? Loading("Loading filing plan…") : review.Plan is { } plan ? BuildReview(plan) : null;
        }
        runningMessage.IsOpen = Model.Running;
        ShowText(error, review.Error ?? startError);
        cancel.IsEnabled = !review.Loading;
        confirm.IsEnabled = CanConfirm;
    }

    private void Confirm()
    {
        if (!CanConfirm) return;
        if (Model.ConfirmFiling(review.Plan, review.Armed, review.Loading, ssn, review.Force, acknowledged))
            Close();
        else
        {
            startError = FinishClassic;
            Render();
        }
    }

    private Control BuildReview(FilePlan plan)
    {
        var panel = Stack(16);
        if (plan.Items.Length == 0) panel.Children.Add(Secondary("Nothing to file"));
        foreach (var problem in plan.Problems) panel.Children.Add(ErrorNotice(problem));
        panel.Children.Add(ViewParts.Notice(InfoBarSeverity.Informational, "Enter your login, emailed code, SSN (if selected below) and signing PIN directly in eForms."));
        panel.Children.Add(Secondary(plan.Items.Length == 1 ? "1 ITEM IN THIS RUN" : $"{plan.Items.Length} ITEMS IN THIS RUN", 12, true));
        panel.Children.Add(ItemsTable(plan));
        panel.Children.Add(Secondary("FILING DETAILS", 12, true));

        var filer = Stack(8, Label($"Filing as: {(plan.Individual ? "Individual" : "Trust")}", strong: true));
        if (plan.Others.Length > 0) filer.Children.Add(Label($"Other responsible persons: {string.Join(", ", plan.Others)}"));
        if (plan.AnswersLine.Length > 0) filer.Children.Add(Label(plan.AnswersLine));
        var details = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 16 };
        AddRow(details, Card(filer), Card(Stack(8, Label("CLEO notification", strong: true), Label(plan.CleoLine))));
        panel.Children.Add(details);
        if (review.Force)
        {
            var ack = new CheckBox { Content = "I understand: file it again", IsChecked = acknowledged };
            ack.IsCheckedChanged += (_, _) =>
            {
                acknowledged = ack.IsChecked == true;
                confirm.IsEnabled = CanConfirm;
            };
            panel.Children.Add(ViewParts.Notice(InfoBarSeverity.Warning,
                "For a disapproved one, fix what it was disapproved for first (eForms has ATF's letter), e.g. a new 5320.23 template if an address was wrong. For one that is already filed, this creates a SECOND application. The form uses your settings as they are now.",
                "Filing again makes a NEW application for the same serial."));
            panel.Children.Add(ack);
        }

        var includeSsn = new CheckBox
        {
            Content = ViewParts.Text($"Enter {plan.SsnQuestion} in the browser on each form (optional; leaving it blank may delay processing)"),
            IsChecked = ssn
        };
        includeSsn.IsCheckedChanged += (_, _) => ssn = includeSsn.IsChecked == true;
        panel.Children.Add(includeSsn);
        panel.Children.Add(ViewParts.Notice(InfoBarSeverity.Warning, "By confirming, you affirm that each is a legitimate Form 1 application (the portal's \"I affirm\"), and you authorize the app to tick the certification and click Sign & Submit for each one, only after every read-back check and the portal's validation pass. You still enter the code and PIN."));
        return Scroll(panel);
    }

    private DataGrid ItemsTable(FilePlan plan)
    {
        var table = Table(plan.Items, Math.Min(220, plan.Items.Length * 32 + 36));
        Column(table, "Serial number", nameof(FilePlan.Item.Serial));
        Column(table, "Model", nameof(FilePlan.Item.Model));
        Column(table, "Caliber", nameof(FilePlan.Item.Caliber), 82);
        table.Columns.Add(new DataGridTemplateColumn
        {
            Header = "OAL", Width = new DataGridLength(88),
            CellTemplate = new FuncDataTemplate<FilePlan.Item>((item, _) => new TextBlock
            {
                Text = $"{item.OverallLength} in", Margin = new Thickness(8, 0), VerticalAlignment = VerticalAlignment.Center
            })
        });
        table.Columns.Add(new DataGridTemplateColumn
        {
            Header = "", Width = new DataGridLength(48),
            CellTemplate = new FuncDataTemplate<FilePlan.Item>((item, scope) =>
            {
                var remove = Named(ViewParts.Button("×", () =>
                {
                    startError = null;
                    _ = review.RemoveAsync(item.Serial);
                }), $"Remove {item.Serial} from this filing");
                remove.Padding = new Thickness(6, 2);
                remove.HorizontalAlignment = HorizontalAlignment.Center;
                remove.VerticalAlignment = VerticalAlignment.Center;
                ToolTip.SetTip(remove, "Remove from this filing");
                return remove;
            })
        });
        return table;
    }
}
