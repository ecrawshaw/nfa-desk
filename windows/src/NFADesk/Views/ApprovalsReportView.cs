using Avalonia.Controls;
using Avalonia.Media;
using NFADesk.Core;

namespace NFADesk.Views;

public sealed class ApprovalsReportView : UserControl
{
    public ApprovalsReportView(ApprovalsReport report)
    {
        var other = string.IsNullOrEmpty(report.OtherNfa) ? "" : $", {report.OtherNfa}";
        var unreadable = report.Unreadable > 0 ? $"; {report.Unreadable} with a type that couldn't be read (not recorded)" : "";
        var content = RunParts.Stack(14, RunParts.Selectable(
            $"{report.Total} approved Form 1{(report.Total == 1 ? "" : "s")}: {report.Suppressors} suppressor(s){other}{unreadable}", 16, true));

        if (report.Alerts is { Length: > 0 })
        {
            var alerts = RunParts.Stack(4, RunParts.Text("Look at these", 14, true));
            foreach (var alert in report.Alerts) alerts.Children.Add(RunParts.Selectable($"• {alert}"));
            content.Children.Add(RunParts.Card(alerts, 10, RunParts.RedTint));
        }

        AddTable(content, "Approved, check these", report.Differs, RunParts.Orange);
        AddTable(content, "Approved, NOT in your records", report.Unknown, RunParts.Blue);
        AddTable(content, "Approved, matches your records", report.Matched, RunParts.Green);

        if (report.Disapproved is { Length: > 0 })
        {
            var rejected = RunParts.Stack(4, RunParts.Text(
                $"Disapproved or returned by ATF ({report.Disapproved.Length})", 14, true, RunParts.Red));
            foreach (var item in report.Disapproved)
                rejected.Children.Add(RunParts.Selectable($"{item.Serial} · caliber {item.Caliber} · filed {item.Filed} · eForms says {item.Status}"));
            rejected.Children.Add(RunParts.Selectable(
                $"{report.MarkedDisapproved?.Length ?? 0} marked disapproved. Find out why first (eForms has ATF's letter), fix it, then file them again (Advanced > Re-file).", 12));
            content.Children.Add(rejected);
        }

        foreach (var serial in report.Correction ?? [])
            content.Children.Add(RunParts.Selectable($"⚠ {serial}: returned for correction: open it in eForms to see what ATF wants", color: RunParts.Orange));
        foreach (var serial in report.Unsure ?? [])
            content.Children.Add(RunParts.Selectable($"⚠ {serial}: not approved in eForms, but its dates don't show whether that's this filing", color: RunParts.Orange));
        foreach (var serial in report.PendingSubmitted ?? [])
            content.Children.Add(RunParts.Selectable($"⚠ {serial}: pending here and in process on eForms, so it was submitted: Resolve pending > It was filed", color: RunParts.Orange));

        var waiting = report.Waiting ?? [];
        var sample = waiting.Length == 0 ? "" : $"  ({string.Join(", ", waiting.Take(12))}{(waiting.Length > 12 ? ", …" : "")})";
        content.Children.Add(RunParts.Selectable($"Filed, not approved yet: {waiting.Length}{sample}"));
        content.Children.Add(Summary(report));

        var scroll = RunParts.Scroll(content);
        scroll.MaxHeight = 300;
        Content = scroll;
    }

    private static void AddTable(StackPanel content, string title, ApprovalsReport.Approved[]? items, IBrush color)
    {
        if (items is not { Length: > 0 }) return;
        var table = RunParts.Stack(4, RunParts.Text($"{title} ({items.Length})", 14, true, color));
        foreach (var item in items)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("120,70,60,95,*"), ColumnSpacing = 6 };
            var notes = item.Notes ?? [];
            var cells = new Control[]
            {
                RunParts.Selectable(item.Serial, 13, mono: true), RunParts.Selectable(item.Caliber, 13),
                RunParts.Selectable(string.IsNullOrEmpty(item.OverallLength) ? "?" : $"{item.OverallLength}\"", 13),
                RunParts.Selectable(item.ApprovedDate, 13),
                RunParts.Selectable(notes.Length == 0 ? "✔" : string.Join("; ", notes), 13, color: notes.Length == 0 ? RunParts.Green : null)
            };
            for (var i = 0; i < cells.Length; i++)
            {
                Grid.SetColumn(cells[i], i);
                row.Children.Add(cells[i]);
            }
            table.Children.Add(row);
        }
        content.Children.Add(table);
    }

    private static Control Summary(ApprovalsReport report)
    {
        var summary = RunParts.Stack(4);
        void Add(string text) => summary.Children.Add(RunParts.Selectable($"✓  {text}", color: RunParts.Green));
        if (report.Updated + report.Added > 0)
            Add($"Inventory updated: {report.Updated} approval(s) recorded, {report.Added} suppressor(s) added.");
        if (report.RecordedFiled is { Length: > 0 } recorded)
            Add($"{recorded.Length} item(s) in process on eForms recorded as filed.");
        if (report.NewNfa > 0) Add($"Other NFA items: {report.NewNfa} added.");
        if (report.Misread > 0) Add($"{report.Misread} suppressor(s) taken off the other NFA list.");
        if (report.SentToServer > 0) Add($"{report.SentToServer} approval PDF(s) saved on your server.");
        summary.Children.Add(RunParts.Text("PDFs: out/approved/", 12, quiet: true));
        return summary;
    }
}
