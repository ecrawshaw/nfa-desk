using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using NFADesk.Core;
using NFADesk.ViewModels;
using NFADesk.ViewModels.Pages;
using static NFADesk.Views.LibraryParts;

namespace NFADesk.Views;

public sealed class ApprovalsPage : UserControl
{
    private readonly MainViewModel model;
    private readonly StackPanel body = new() { Classes = { "page" }, Spacing = 16 };
    private readonly Control? overflow;
    private bool reportExpanded;

    public ApprovalsPage(MainViewModel model, Control? overflow = null)
    {
        this.model = model;
        this.overflow = overflow;
        Content = new ScrollViewer { Content = body, Padding = new Thickness(0, 0, 16, 0) };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        model.PropertyChanged += ModelChanged;
        Render();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        model.PropertyChanged -= ModelChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.Snapshot) or nameof(MainViewModel.TrustName) or
            nameof(MainViewModel.CanUseWorkspace) or nameof(MainViewModel.LastApprovals) or
            nameof(MainViewModel.LastApprovalsAt) or nameof(MainViewModel.LastApprovalsBaseline) or nameof(MainViewModel.Running))
            Render();
    }

    private void Render()
    {
        // Release the shared overflow before rebuilding the header.
        if (overflow?.Parent is Panel previousActions) previousActions.Children.Remove(overflow);
        body.Children.Clear();
        var groups = ApprovalGroups.From(model.Snapshot,
            model.LastApprovals is null ? null : model.LastApprovalsBaseline);
        var check = ViewParts.Button("Check approvals", () => model.OpenBrowserJob(BrowserJobMode.Approvals), true);
        check.IsEnabled = model.CanUseWorkspace;
        body.Children.Add(Header("Approval check",
            ApprovalGroups.Subtitle(model.LastApprovalsAt, model.Snapshot.Seen, model.TrustName), check, overflow));
        if (model.LastApprovals is { } report) AddResults(groups, report);

        var ready = Heading("Approved · ready to build", groups.ReadyToBuild.Length);
        body.Children.Add(NextUp(groups, ready));
        body.Children.Add(SectionCard(ready, ApprovedTable(groups.ReadyToBuild)));
        body.Children.Add(SectionCard(Heading("Approved and built", groups.Built.Length), ApprovedTable(groups.Built)));
        body.Children.Add(SectionCard(Heading("Still at ATF", groups.Waiting.Length), groups.Waiting.Length == 0
            ? Empty("No applications are waiting on ATF.")
            : Table(groups.Waiting, ItemColumn(), ItemText("Application", item => item.Application),
                ItemText("Filed", item => DateText(item.Filed), 115),
                ItemText("Pending", item => ApprovalGroups.DaysWaiting(item.Filed, DateOnly.FromDateTime(DateTime.Today)), 132))));
        if (model.LastApprovalsAt is not null)
        {
            var note = Secondary("Browser session ended securely. No credentials were stored.", 12);
            note.Margin = new Thickness(0, 16, 0, 0);
            body.Children.Add(note);
        }
    }

    private void AddResults(ApprovalGroups groups, ApprovalsReport report)
    {
        var items = groups.NewlyApproved;
        var count = items.Length;
        var summary = count == 0 ? "No additional items in your inventory are approved."
            : $"{count} newly approved {(count == 1 ? "item is" : "items are")} recorded in your inventory.";
        body.Children.Add(ViewParts.Notice(InfoBarSeverity.Success, summary, groups.ResultTitle,
            ViewParts.Button("View inventory", () => model.Section = Section.Inventory)));
        body.Children.Add(SectionCard(Heading("Newly approved", count),
            count == 0 ? Empty("No new approvals found in this check.")
            : Table(items, ItemColumn(), ItemText("Application number", item => DateText(item.Application)),
                ItemText("Filed", item => DateText(item.Filed), 100), ItemText("Approved", item => DateText(item.Approved), 100),
                Column<InventoryItem>("Approval PDF", item => item.Pdf.Length == 0 ? Secondary("—") :
                    ViewParts.Button("Open PDF", () => OpenDocument(model, item.Pdf)), 115))));
        var disclosure = new Expander
        {
            Header = "All approvals on eForms", IsExpanded = reportExpanded,
            HorizontalAlignment = HorizontalAlignment.Stretch, Content = new ApprovalsReportView(report)
        };
        disclosure.PropertyChanged += (_, e) =>
        {
            if (e.Property == Expander.IsExpandedProperty) reportExpanded = disclosure.IsExpanded;
        };
        body.Children.Add(disclosure);
    }

    private Control NextUp(ApprovalGroups groups, Control ready)
    {
        var next = new StackPanel { Spacing = 12, Children = { ViewParts.Text("Next up", 16, true) } };
        var waiting = groups.Waiting.Length;
        if (waiting > 0)
        {
            next.Children.Add(Across(Description("Prepare CLEO copies",
                    $"{waiting} filed {(waiting == 1 ? "application is" : "applications are")} ready for notification packets."),
                ViewParts.Button("Make packets", () => model.Section = Section.CleoPackets)));
            next.Children.Add(new Separator());
        }
        var approved = groups.ReadyToBuild.Length;
        next.Children.Add(Across(Description("Record your builds",
                $"{approved} approved {(approved == 1 ? "item" : "items")} ready to build. Mark each item built when the work is complete."),
            ViewParts.Button("Open approved items", () => ready.BringIntoView())));
        return Card(next);
    }

    private static StackPanel Description(string title, string text) =>
        new() { Spacing = 4, Children = { ViewParts.Text(title, 14, true), Secondary(text, 12) } };

    private Control ApprovedTable(InventoryItem[] items) => items.Length == 0 ? Empty("No items in this group.")
        : Table(items, ItemColumn(), ItemText("Filed", item => DateText(item.Filed), 94),
            ItemText("Approved", item => DateText(item.Approved), 94), ItemText("Application", item => item.Application),
            Column<InventoryItem>("Actions", item =>
            {
                var pdf = ViewParts.Button("Open approval PDF", () => OpenDocument(model, item.Pdf));
                pdf.IsEnabled = item.Pdf.Length > 0;
                var actions = ViewParts.Row(pdf);
                if (!item.Built && item.Id.StartsWith("inventory:", StringComparison.Ordinal))
                {
                    var record = ViewParts.Button("Record build…", () => RecordBuild(item));
                    record.IsEnabled = !model.Running;
                    actions.Children.Add(record);
                }
                return actions;
            }, 314));

    private void RecordBuild(InventoryItem item)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var window = new Window
        {
            Title = "Record build", Width = 460, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var done = ViewParts.Button("Done", window.Close);
        done.HorizontalAlignment = HorizontalAlignment.Right;
        done.IsCancel = true;
        window.Content = new StackPanel
        {
            Margin = new Thickness(24), Spacing = 16,
            Children = { ViewParts.Text("Record build", 20, true), ItemLabel(item), new ItemActions(model, item, window), done }
        };
        _ = window.ShowDialog(owner);
    }
}
