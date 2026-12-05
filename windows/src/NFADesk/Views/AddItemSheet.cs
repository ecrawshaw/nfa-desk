using Avalonia.Controls;
using Avalonia.Layout;
using NFADesk.Core;
using NFADesk.ViewModels;
using static NFADesk.Views.FilingControls;

namespace NFADesk.Views;

public sealed class AddItemSheet : FilingSheet
{
    private readonly NumericUpDown count = Named(new NumericUpDown
    {
        Minimum = 1, Maximum = 100, Value = 1, FormatString = "0", ParsingNumberStyle = System.Globalization.NumberStyles.Integer, ClipValueToMinMax = true,
        Width = 100, HorizontalAlignment = HorizontalAlignment.Left
    }, "How many");
    private readonly TextBox serial = Named(new TextBox { Watermark = "e.g. A101", FontFamily = Monospace }, "Serial number");
    private readonly TextBox caliber = Named(new TextBox { Watermark = "e.g. 30" }, "Caliber");
    private readonly TextBox length = Named(new TextBox { Watermark = "inches", Width = 90 }, "Overall length");
    private readonly TextBlock serialLabel = Secondary("Serial number");
    private readonly StackPanel report = Stack(8);
    private readonly ContentControl body = new();
    private readonly ContentControl footer = new();
    private readonly FilingPreview<AddPreview> preview = new();
    private readonly Button add;
    private readonly Button cancel;
    private readonly Button nfaCancel;
    private readonly Control fields;
    private readonly Control nfa;
    private readonly TabControl kinds;
    private readonly Control suppressorButtons;
    private readonly Control nfaButtons;
    private bool loaded;
    private bool saving;
    private bool closed;
    private string? error;

    public AddItemSheet(MainViewModel model) : base(model, 520, 472)
    {
        add = ViewParts.Button("Add", () => _ = SaveAsync(), accent: true);
        cancel = CloseButton();
        nfaCancel = CloseButton();
        suppressorButtons = Footer(Secondary("Select queued items in the pipeline to file.", 12), cancel, add);
        nfaButtons = Footer(null, nfaCancel,
            ViewParts.Button("Add an SBR, SBS or AOW…", () => _ = CloseThenAsync(() => Model.ShowNfaAdd = true), accent: true));

        var form = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 16, RowSpacing = 12 };
        AddRow(form, Secondary("How many"), count);
        AddRow(form, serialLabel, serial);
        AddRow(form, Secondary("Caliber"), caliber);
        AddRow(form, Secondary("Overall length"), ViewParts.Row(length, FieldLabel("in")));
        fields = Scroll(Stack(16, ViewParts.Card(form), report));
        nfa = ViewParts.Card(Stack(8,
            ViewParts.Text("An SBR, SBS or AOW made from an existing receiver needs its markings: maker, city and state, model, barrel length and an optional photo."),
            Secondary("Have the receiver (or a clear photo of its markings) in front of you.")));
        kinds = new TabControl { ItemsSource = new[] { new TabItem { Header = "Suppressors" }, new TabItem { Header = "SBR, SBS or AOW" } }, SelectedIndex = 0 };
        kinds.SelectionChanged += (_, _) => SelectKind();
        Content = Layout(Stack(8, ViewParts.Title("Add to the queue"), kinds), body, footer, 12);

        foreach (var field in new[] { serial, caliber, length }) field.TextChanging += (_, _) => RefreshPreview();
        count.ValueChanged += (_, _) => RefreshPreview();
        AttachedToVisualTree += (_, _) => _ = LoadAsync();
        DetachedFromVisualTree += (_, _) => { closed = true; preview.Invalidate(); };
        preview.Changed += Render;
        SelectKind();
        Render();
    }

    private static Border SerialChip(string serial)
    {
        var chip = ViewParts.Chip(serial, "queued");
        ((TextBlock)chip.Child!).FontFamily = Monospace;
        return chip;
    }

    protected override bool PreventClose => saving;
    private int Count => (int)(count.Value ?? 1);
    private bool Ready => loaded && !saving && preview.IsCurrent && preview.Value is { Problems.Length: 0, Serials.Length: > 0 };
    private object Parameters() => new { Count, Serial = serial.Text ?? "", Caliber = caliber.Text ?? "", Length = length.Text ?? "" };

    private void SelectKind()
    {
        var suppressor = kinds.SelectedIndex == 0;
        add.IsDefault = suppressor;
        body.Content = suppressor ? fields : nfa;
        footer.Content = suppressor ? suppressorButtons : nfaButtons;
    }

    private async Task LoadAsync()
    {
        try
        {
            var defaults = await Model.EngineAsync<AddDefaults>("add_defaults");
            if (closed) return;
            serial.Text = defaults.Serial;
            caliber.Text = defaults.Caliber;
            length.Text = defaults.Length;
        }
        catch (Exception) { }
        if (closed) return;
        loaded = true;
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        if (!loaded || saving || closed) return;
        var parameters = Parameters();
        _ = preview.RefreshAsync(TimeSpan.FromMilliseconds(250), () => Model.EngineAsync<AddPreview>("add_preview", parameters));
    }

    private void Render()
    {
        add.Content = saving ? "Adding…" : Count == 1 ? "Add" : $"Add {Count}";
        add.IsEnabled = Ready;
        kinds.IsEnabled = fields.IsEnabled = cancel.IsEnabled = !saving;
        serialLabel.Text = Count == 1 ? "Serial number" : "First serial";
        Named(serial, serialLabel.Text);
        report.Children.Clear();
        if (preview.Value is { } result)
        {
            if (result.Serials.Length > 0)
            {
                report.Children.Add(Secondary(result.Serials.Length == 1 ? "Will add" : $"Will add {result.Serials.Length}", 12, true));
                var chips = ViewParts.Row(result.Serials.Take(30).Select(value =>
                    (Control)SerialChip(value)).ToArray());
                if (result.Serials.Length > 30) chips.Children.Add(Secondary("…"));
                report.Children.Add(new ScrollViewer
                {
                    Content = chips,
                    HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
                });
            }
            foreach (var problem in result.Problems) report.Children.Add(ErrorNotice(problem));
        }
        if ((error ?? preview.Error) is { } issue) report.Children.Add(ErrorNotice(issue));
    }

    private async Task SaveAsync()
    {
        if (!Ready || kinds.SelectedIndex != 0) return;
        var added = preview.Value!.Serials;
        var parameters = Parameters();
        saving = true;
        error = null;
        Render();
        try
        {
            await Model.EngineAsync<Ignored>("add", parameters);
            Model.DidWrite(FilingSheetText.AddedSerials(added));
            saving = false;
            Close();
        }
        catch (Exception ex)
        {
            saving = false;
            error = ex.Message;
            Render();
        }
    }
}
