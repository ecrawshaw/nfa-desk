using Avalonia;
using Avalonia.Controls;
using FluentAvalonia.UI.Controls;
using Avalonia.Layout;
using NFADesk.Core;
using NFADesk.ViewModels;
using static NFADesk.Views.FilingControls;

namespace NFADesk.Views;

public sealed class AdvancedSheet : FilingSheet
{
    private sealed record RefileItem(string Serial, string Caliber, string Status, string Application);
    private sealed record RefileList(RefileItem[] Items);
    private sealed record Redated(string[] Written, string[] Problems);
    private sealed record PreviewLine(string Kind, string Text);
    private sealed record PreviewResult(PreviewLine[] Lines);
    private sealed record BackupResult(string Records, string Folder, long CopiedFiles, string Error);

    private readonly StackPanel previewLines = Stack(2);
    private readonly StackPanel refileRows = Stack(8);
    private readonly StackPanel messages = Stack(4);
    private readonly InfoBar error = ErrorNotice();
    private readonly TextBox date = Named(new TextBox { Watermark = "MM/DD/YYYY", Width = 140 }, "Signature date");
    private readonly ComboBox previewPicker;
    private readonly ComboBox redatePicker;
    private readonly Button preview;
    private readonly Button redate;
    private readonly Button backup;
    private readonly TabControl tabs;
    private readonly TabItem updates = new() { Header = "Updates" };
    private bool busy;
    private bool closed;

    public AdvancedSheet(MainViewModel model) : base(model, 760, 600)
    {
        date.Text = FilingSheetText.SignatureDate(DateTime.Today);
        var items = model.Snapshot.Items.Reverse().ToArray();
        previewPicker = ItemPicker(items);
        redatePicker = ItemPicker(items);
        previewPicker.SelectionChanged += (_, _) => SyncSelection(previewPicker, redatePicker);
        redatePicker.SelectionChanged += (_, _) => SyncSelection(redatePicker, previewPicker);
        preview = ViewParts.Button("Preview", () => _ = RunAsync(PreviewAsync));
        redate = ViewParts.Button("Regenerate", () => _ = RunAsync(RedateAsync));
        backup = ViewParts.Button("Back up now", () => _ = RunAsync(BackUpAsync));

        var previewTab = LayoutTab(Secondary("Shows every portal step with the values it would type, without opening the browser."),
            Scroll(previewLines), ItemRow(previewPicker, preview));
        var redateTab = Stack(10,
            Secondary("Stamps the 5320.23 (every responsible person's, and the CLEO copies) with another signature date."),
            ItemRow(redatePicker), ViewParts.Row(date, redate));
        var refileTab = LayoutTab(Secondary("Files a disapproved or already filed item again: a NEW application. You confirm that in the next step."), Scroll(refileRows));
        var backupTab = Stack(10, Secondary("Makes the records backup now, and copies everything to your backup folder if one is set (Settings)."), backup);
        tabs = new TabControl
        {
            ItemsSource = new[]
            {
                new TabItem { Header = "Preview steps", Content = previewTab },
                new TabItem { Header = "Re-date a 5320.23", Content = redateTab },
                new TabItem { Header = "Re-file", Content = refileTab },
                new TabItem { Header = "Back up now", Content = backupTab },
                updates
            },
            SelectedIndex = 0
        };
        tabs.SelectionChanged += (_, args) =>
        {
            if (!ReferenceEquals(args.Source, tabs)) return;
            ClearMessages();
            previewLines.Children.Clear();
            updates.Content = ReferenceEquals(tabs.SelectedItem, updates) ? new UpdatePane(Model) : null;
        };
        Content = Layout(ViewParts.Text("Advanced", 22, true), tabs,
            Stack(8, messages, error, Footer(null, CloseButton("Close"))), 14);
        AttachedToVisualTree += (_, _) => _ = LoadRefileAsync();
        DetachedFromVisualTree += (_, _) => closed = true;
        refileRows.Children.Add(Secondary("Nothing is marked filed or disapproved."));
        ClearMessages();
        RenderButtons();
    }

    private string Serial => (previewPicker.SelectedItem as InventoryItem)?.Serial ?? "";

    private static ComboBox ItemPicker(InventoryItem[] items)
    {
        var picker = Picker(items, item => $"{item.Serial}  (caliber {item.Caliber}, {(item.Status.Length == 0 ? "queued" : item.Status)})", "Item");
        picker.SelectedIndex = items.Length == 0 ? -1 : 0;
        return picker;
    }

    private void SyncSelection(ComboBox source, ComboBox target)
    {
        if (target.SelectedIndex != source.SelectedIndex) target.SelectedIndex = source.SelectedIndex;
        RenderButtons();
    }

    private static Control ItemRow(ComboBox picker, Button? action = null)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 8, MaxWidth = 560,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        if (action is null) AddRow(grid, FieldLabel("Item"), picker);
        else AddRow(grid, FieldLabel("Item"), picker, action);
        return grid;
    }

    private static Control LayoutTab(Control description, Control body, Control? actions = null)
    {
        var panel = new DockPanel();
        var header = actions is null ? description : Stack(10, description, actions);
        header.Margin = new Thickness(0, 0, 0, 10);
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.AddRange([header, body]);
        return panel;
    }

    private async Task LoadRefileAsync()
    {
        try
        {
            var list = await Model.EngineAsync<RefileList>("refile_candidates");
            if (closed || list.Items.Length == 0) return;
            refileRows.Children.Clear();
            foreach (var item in list.Items)
            {
                var serial = Label(item.Serial);
                serial.FontFamily = Monospace;
                var refile = ViewParts.Button("File again…", () => _ = CloseThenAsync(() => Model.OpenFiling([item.Serial], force: true)));
                var row = new Grid { ColumnDefinitions = new("140,110,Auto,*,Auto"), ColumnSpacing = 8 };
                var status = Label(FilingSheetText.Status(item.Status), item.Status == "filed" ? WarningBrush : ErrorBrush, 12, true);
                AddRow(row, serial, ViewParts.Text($"caliber {item.Caliber}"), status,
                    Secondary(item.Application.Length == 0 ? "" : $"#{item.Application}"), refile);
                foreach (var cell in row.Children) cell.VerticalAlignment = VerticalAlignment.Center;
                refileRows.Children.Add(Card(row));
            }
        }
        catch (Exception) { }
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (busy) return;
        busy = true;
        ClearMessages();
        RenderButtons();
        try { await action(); }
        catch (Exception ex) { if (!closed) ShowText(error, ex.Message); }
        busy = false;
        if (!closed) RenderButtons();
    }

    private void ClearMessages()
    {
        ShowText(error, null);
        messages.Children.Clear();
    }

    private void RenderButtons()
    {
        preview.IsEnabled = redate.IsEnabled = !busy && Serial.Length > 0;
        backup.IsEnabled = !busy;
        preview.Content = busy ? "Working…" : "Preview";
        redate.Content = busy ? "Working…" : "Regenerate";
        backup.Content = busy ? "Backing up…" : "Back up now";
    }

    private async Task PreviewAsync()
    {
        if (Serial.Length == 0) return;
        var result = await Model.EngineAsync<PreviewResult>("preview", new { Serial });
        if (closed) return;
        previewLines.Children.Clear();
        foreach (var line in result.Lines)
        {
            var text = Label(line.Text, line.Kind is "warn" or "error" ? WarningBrush : null, 12);
            text.FontFamily = Monospace;
            previewLines.Children.Add(text);
        }
    }

    private async Task RedateAsync()
    {
        if (Serial.Length == 0) return;
        var result = await Model.EngineAsync<Redated>("redate", new { Serial, Date = date.Text ?? "" });
        if (closed) return;
        foreach (var written in result.Written) messages.Children.Add(Label($"Wrote {written}", SuccessBrush));
        if (result.Problems.Length > 0) ShowText(error, string.Join("\n", result.Problems));
    }

    private async Task BackUpAsync()
    {
        var result = await Model.EngineAsync<BackupResult>("backup_now");
        if (closed) return;
        if (result.Error.Length > 0)
        {
            ShowText(error, result.Error);
            return;
        }
        messages.Children.Add(Label(result.Records.Length == 0 ? "Records unchanged since the last backup."
            : $"Records backup: {result.Records}", SuccessBrush));
        if (result.Folder == "ok") messages.Children.Add(Label($"Backup folder: {result.CopiedFiles} file(s) copied.", SuccessBrush));
        if (result.Folder == "missing") ShowText(error, "Your backup folder isn't reachable (a disconnected drive?).");
    }
}
