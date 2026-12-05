using Avalonia;
using Avalonia.Controls;
using FluentAvalonia.UI.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using NFADesk.Core;
using NFADesk.ViewModels;
using static NFADesk.Views.FilingControls;

namespace NFADesk.Views;

public sealed class PresetSheet : FilingSheet
{
    private readonly FilingPresetDraft draft = new();
    private readonly FilingPreview<PresetPreview> preview = new();
    private readonly TextBox serial = Named(new TextBox { Watermark = "First serial number" }, "First serial number");
    private readonly ComboBox designs = Picker(Array.Empty<SubmissionPreset>(), preset => $"{preset.Name} · {preset.Variants.Length} variants", "Design pack");
    private readonly StackPanel catalogProblems = Stack(4);
    private readonly StackPanel variants = Stack(0);
    private readonly StackPanel previewProblems = Stack(6);
    private readonly TextBlock previewCount = Secondary("· 0 items", 12, true);
    private readonly ProgressBar previewProgress = new() { Width = 36, Height = 4, IsIndeterminate = true, IsVisible = false };
    private readonly InfoBar error = ErrorNotice();
    private readonly ContentControl body = new();
    private readonly ContentControl footer = new();
    private readonly Button dismiss;
    private readonly Button cancel;
    private readonly Button add;
    private readonly DataGrid previewTable;
    private readonly Control picker;
    private readonly Control editor;
    private bool loaded;
    private bool closed;
    private bool saving;
    private string mode = "keep";
    private string? catalogError;
    private string? saveError;
    private string[] added = [];

    public PresetSheet(MainViewModel model) : base(model, 820, 800)
    {
        var heading = Stack(4, ViewParts.Title("Add from a preset"),
            Secondary("One pack. A consistent starting point for every item."));
        dismiss = Named(ViewParts.Button("×", Close), "Close");
        dismiss.VerticalAlignment = VerticalAlignment.Top;
        var top = new DockPanel();
        DockPanel.SetDock(dismiss, Dock.Right);
        top.Children.AddRange([dismiss, heading]);

        picker = ViewParts.Row(
            ViewParts.Button("Single item", () => _ = CloseThenAsync(() => Model.ShowAdd = true)),
            new Button { Content = "From preset", IsEnabled = false },
            ViewParts.Button("SBR / SBS / AOW", () => _ = CloseThenAsync(() => Model.ShowNfaAdd = true)));
        var row = new Grid { ColumnDefinitions = new("*,250"), ColumnSpacing = 20 };
        AddRow(row, Stack(6, FieldLabel("Design pack"), designs), Stack(6, FieldLabel("First serial number"), serial));

        var variantPanel = Stack(4, VariantRow(new Control[]
        {
            new TextBlock(), Secondary("Variant", 12), Secondary("Caliber", 12), Secondary("OAL", 12), Secondary("Count", 12)
        }), new Separator(), new ScrollViewer { Content = variants, MaxHeight = 288 });
        var keep = new RadioButton { Content = "Keep model names", GroupName = "PresetModelMode", IsChecked = true };
        var useNa = new RadioButton { Content = "Use “N/A”", GroupName = "PresetModelMode" };
        keep.IsCheckedChanged += (_, _) => { if (keep.IsChecked == true) SetMode("keep"); };
        useNa.IsCheckedChanged += (_, _) => { if (useNa.IsChecked == true) SetMode("na"); };

        previewTable = Table(Array.Empty<PresetPreview.Row>(), 120);
        Column(previewTable, "Serial", nameof(PresetPreview.Row.SerialNumber));
        Column(previewTable, "Caliber", nameof(PresetPreview.Row.Caliber), 95);
        Column(previewTable, "Length (in)", nameof(PresetPreview.Row.OverallLength), 112);
        Column(previewTable, "Model", nameof(PresetPreview.Row.Model));
        previewTable.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Status", Width = new DataGridLength(95),
            CellTemplate = new FuncDataTemplate<PresetPreview.Row>((_, _) =>
            {
                var status = Secondary("Queued");
                status.VerticalAlignment = VerticalAlignment.Center;
                status.Margin = new Thickness(8, 0);
                return status;
            })
        });

        editor = Scroll(Stack(12, catalogProblems, row, Card(variantPanel), ViewParts.Row(keep, useNa),
            ViewParts.Row(Secondary("INVENTORY PREVIEW", 12, true), previewCount, previewProgress),
            previewProblems, previewTable, Secondary("Serial numbers increment automatically.", 12)));
        var editorBody = new DockPanel();
        DockPanel.SetDock(picker, Dock.Top);
        picker.Margin = new Thickness(0, 0, 0, 12);
        editorBody.Children.AddRange([picker, editor]);
        body.Content = editorBody;
        cancel = CloseButton();
        add = ViewParts.Button("Add 0 items", () => _ = SaveAsync(), accent: true);
        footer.Content = Stack(8, error, Footer(null, cancel, add));
        Content = Layout(Stack(12, top, new Separator()), body, footer);

        designs.SelectionChanged += (_, _) => SelectPreset();
        serial.TextChanging += (_, _) =>
        {
            if (!loaded) return;
            draft.HasInteracted = true;
            RefreshPreview();
        };
        preview.Changed += Render;
        AttachedToVisualTree += (_, _) => _ = LoadAsync();
        DetachedFromVisualTree += (_, _) =>
        {
            closed = true;
            preview.Invalidate();
            Model.PresetPreselect = null;
        };
        Render();
    }

    protected override bool PreventClose => saving;
    private bool Ready => !saving && saveError is null && preview.IsCurrent && preview.Value is { Problems.Length: 0, Rows.Length: > 0 };

    private async Task LoadAsync()
    {
        try
        {
            var catalog = await Model.EngineAsync<PresetCatalog>("presets");
            if (closed) return;
            designs.ItemsSource = catalog.Presets;
            foreach (var problem in catalog.Problems) catalogProblems.Children.Add(ViewParts.Notice(InfoBarSeverity.Warning, problem));
            if (catalog.Presets.Length == 0)
                catalogProblems.Children.Add(Secondary("No presets found in presets/ or data/presets/."));
            var defaults = await Model.EngineAsync<AddDefaults>("add_defaults");
            if (closed) return;
            serial.Text = defaults.Serial;
            designs.SelectedItem = catalog.Presets.FirstOrDefault(preset => preset.Id == Model.PresetPreselect)
                ?? catalog.Presets.FirstOrDefault();
        }
        catch (Exception ex) { catalogError = ex.Message; }
        if (closed) return;
        loaded = true;
        RefreshPreview();
        Render();
    }

    private void SelectPreset()
    {
        if (loaded) draft.HasInteracted = true;
        draft.Select(designs.SelectedItem as SubmissionPreset);
        variants.Children.Clear();
        foreach (var variant in draft.Preset?.Variants ?? [])
        {
            variants.Children.Add(BuildVariant(variant));
            variants.Children.Add(new Separator());
        }
        RefreshPreview();
    }

    private Control BuildVariant(SubmissionPreset.Variant variant)
    {
        var include = Named(new CheckBox { MinWidth = 0 }, $"Include {variant.Label}");
        var options = Picker(variant.Calibers, caliber => caliber.Label, $"Caliber for {variant.Label}");
        options.SelectedIndex = variant.Calibers.Length == 0 ? -1 : 0;
        var count = Named(new NumericUpDown
        {
            Minimum = 1, Maximum = 100, Value = 1, FormatString = "0", ParsingNumberStyle = System.Globalization.NumberStyles.Integer, ClipValueToMinMax = true, IsEnabled = false
        }, $"Count for {variant.Label}");
        include.IsCheckedChanged += (_, _) =>
        {
            var selected = include.IsChecked == true;
            count.IsEnabled = selected;
            if (!selected) count.Value = 1;
            draft.SetCount(variant.Id, selected ? (int)(count.Value ?? 1) : 0);
            RefreshPreview();
        };
        count.ValueChanged += (_, _) =>
        {
            if (include.IsChecked != true) return;
            draft.SetCount(variant.Id, (int)(count.Value ?? 1));
            RefreshPreview();
        };
        options.SelectionChanged += (_, _) =>
        {
            if (options.SelectedItem is not SubmissionPreset.Variant.Caliber caliber) return;
            draft.SetCaliber(variant.Id, caliber.Value);
            RefreshPreview();
        };
        return VariantRow([include, Stack(3, ViewParts.Text(variant.Label, 14, true), Secondary(variant.Model, 12)),
            options, FieldLabel($"{variant.OverallLength}″"), count]);
    }

    private static Grid VariantRow(Control[] children)
    {
        var row = new Grid { ColumnDefinitions = new("30,*,160,70,100"), ColumnSpacing = 8, Margin = new Thickness(4) };
        AddRow(row, children);
        foreach (var child in children) child.VerticalAlignment = VerticalAlignment.Center;
        return row;
    }

    private void SetMode(string value)
    {
        mode = value;
        draft.HasInteracted = true;
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        if (!loaded || saving || closed || added.Length > 0) return;
        saveError = null;
        if (draft.Preset is null)
        {
            preview.Invalidate();
            Render();
            return;
        }
        var parameters = draft.Parameters(serial.Text ?? "", mode);
        _ = preview.RefreshAsync(TimeSpan.FromMilliseconds(300), () => Model.EngineAsync<PresetPreview>("preset_preview", parameters));
    }

    private void Render()
    {
        if (preview.IsCurrent) catalogError = null;
        var count = preview.Value?.Rows.Length ?? 0;
        previewCount.Text = $"· {ViewParts.Count(count, "item")}";
        previewProgress.IsVisible = preview.Loading;
        previewProblems.Children.Clear();
        foreach (var problem in preview.Value?.Problems ?? [])
            previewProblems.Children.Add(draft.IsInitialProblem(problem) ? Secondary(problem) : ErrorNotice(problem));
        var rows = preview.Value?.Rows ?? [];
        previewTable.ItemsSource = rows;
        previewTable.Height = Math.Clamp(rows.Length * 33 + 32, 34, 132);
        add.Content = saving ? "Adding…" : $"Add {ViewParts.Count(count, "item")}";
        add.IsEnabled = Ready;
        dismiss.IsEnabled = cancel.IsEnabled = picker.IsEnabled = !saving;
        editor.IsEnabled = loaded && !saving;
        ShowText(error, saveError ?? preview.Error ?? catalogError);
    }

    private async Task SaveAsync()
    {
        if (!Ready) return;
        var parameters = draft.Parameters(serial.Text ?? "", mode);
        saving = true;
        saveError = null;
        Render();
        try
        {
            var result = await Model.EngineAsync<PresetAdded>("preset_add", parameters);
            added = result.Added;
            Model.DidWrite($"Added {ViewParts.Count(added.Length, "item")} from a preset");
        }
        catch (Exception ex) { saveError = ex.Message; }
        saving = false;
        Render();
        if (added.Length == 0) return;
        preview.Invalidate();
        body.Content = ViewParts.Notice(InfoBarSeverity.Success, string.Join(", ", added),
            $"Added {ViewParts.Count(added.Length, "item")} to the queue");
        footer.Content = Footer(null, CloseButton("Close"),
            ViewParts.Button("File these now", () => _ = FileAddedAsync(), accent: true));
    }

    private async Task FileAddedAsync()
    {
        if (Dialog is not { } owner || !Model.CanUseWorkspace) return;
        var wizard = new FilingWizard(Model, added);
        await wizard.CreateWindow("File queued items").ShowDialog(owner);
        Close();
    }
}
