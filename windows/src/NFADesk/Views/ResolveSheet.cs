using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using FluentAvalonia.UI.Controls;
using NFADesk.Core;
using NFADesk.ViewModels;
using static NFADesk.Views.FilingControls;

namespace NFADesk.Views;

public sealed class ResolveSheet : FilingSheet
{
    private readonly Dictionary<string, string> numbers = [];
    private readonly HashSet<string> resolved = [];
    private readonly StackPanel rows = Stack(14);
    private readonly InfoBar error = ErrorNotice();
    private readonly Button close;
    private string[] displayed = [];
    private bool working;

    public ResolveSheet(MainViewModel model) : base(model, 680, 480)
    {
        close = CloseButton("Close");
        Content = Layout(Stack(18, ViewParts.Text("Resolve pending items", 22, true),
            ViewParts.Text("Pending means Sign & Submit was clicked but the confirmation was never seen. Check the eForms dashboard for this serial before choosing."),
            ViewParts.Text("Already approved? Close this, open the item and choose Mark Approved.", 12)),
            Scroll(rows), Stack(8, error, Footer(null, close)), 18);
        AttachedToVisualTree += (_, _) =>
        {
            Model.PropertyChanged += ModelChanged;
            RenderRows();
        };
        DetachedFromVisualTree += (_, _) => Model.PropertyChanged -= ModelChanged;
        ShowText(error, null);
    }

    protected override bool PreventClose => working;

    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainViewModel.Snapshot)) RenderRows();
    }

    private void RenderRows()
    {
        var serials = Model.Snapshot.Items.Where(item => item.Status == "pending" && !resolved.Contains(item.Serial))
            .Select(item => item.Serial).ToArray();
        if (serials.SequenceEqual(displayed)) return;
        displayed = serials;
        rows.Children.Clear();
        foreach (var serial in serials) rows.Children.Add(BuildRow(serial));
    }

    private Control BuildRow(string serial)
    {
        const string numberLabel = "Application number (digits only)";
        var number = Named(new TextBox { Watermark = numberLabel, Text = numbers.GetValueOrDefault(serial) }, numberLabel);
        var filed = ViewParts.Button("It was filed", () => _ = ResolveAsync(serial, true));
        filed.IsEnabled = !string.IsNullOrEmpty(number.Text);
        number.TextChanging += (_, _) =>
        {
            var digits = FilingSheetText.ApplicationNumber(number.Text ?? "");
            numbers[serial] = digits;
            filed.IsEnabled = digits.Length > 0;
        };
        number.TextChanged += (_, _) =>
        {
            var text = number.Text ?? "";
            var digits = FilingSheetText.ApplicationNumber(text);
            if (text == digits) return;
            var caret = FilingSheetText.ApplicationNumber(text[..Math.Clamp(number.CaretIndex, 0, text.Length)]).Length;
            number.Text = digits;
            number.CaretIndex = caret;
        };
        var fields = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        AddRow(fields, number, filed);
        var serialLabel = Label(serial, strong: true);
        serialLabel.FontFamily = Monospace;
        return Card(Stack(10, serialLabel, fields,
            ViewParts.Button("It was NOT filed: put it back in the queue", () => _ = ConfirmReturnAsync(serial))));
    }

    private async Task ConfirmReturnAsync(string serial)
    {
        if (working || Dialog is not { } owner) return;
        if (await ViewParts.ConfirmAsync(owner, $"Return {serial} to the queue?",
            "Confirm that you checked the eForms dashboard and this serial was not filed.", "Cancel", "It was NOT filed"))
            await ResolveAsync(serial, false);
    }

    private async Task ResolveAsync(string serial, bool filed)
    {
        var number = numbers.GetValueOrDefault(serial, "");
        if (working || !displayed.Contains(serial) || (filed && number.Length == 0)) return;
        working = true;
        rows.IsEnabled = close.IsEnabled = false;
        ShowText(error, null);
        try
        {
            await Model.EngineAsync<Ignored>("resolve", new { Serial = serial, Filed = filed, Number = number });
            resolved.Add(serial);
            RenderRows();
            Model.DidWrite($"{serial}: {(filed ? "filed" : "returned to queue")}");
        }
        catch (Exception ex) { ShowText(error, ex.Message); }
        working = false;
        rows.IsEnabled = close.IsEnabled = true;
    }
}
