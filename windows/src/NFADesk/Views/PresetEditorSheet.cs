using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using FluentAvalonia.UI.Controls;
using NFADesk.Core;
using NFADesk.ViewModels;
using NFADesk.ViewModels.Pages;
using static NFADesk.Views.FilingControls;

namespace NFADesk.Views;

/// <summary>New preset, or edit one. The engine saves it to data/presets/ (yours); saving a shared preset makes your
/// own copy, which replaces the shared one until you delete it.</summary>
public sealed class PresetEditorSheet : FilingSheet
{
    private sealed class DraftCaliber
    {
        public string Value = "";
        public string Label = "";
    }

    private sealed class DraftModel
    {
        public string Key = "";
        public string Label = "";
        public string Model = "";
        public string Length = "";
        public List<DraftCaliber> Calibers = [new()];
    }

    public sealed record SaveResult(bool Saved, string Id, string[] Problems);

    private readonly LibraryPresetCatalog.Preset? existing;
    private readonly Action saved;
    private readonly List<DraftModel> models = [];
    private readonly StackPanel modelCards = Stack(12);
    private readonly TextBox name, designer, source;
    private readonly StackPanel problems = Stack(4);
    private readonly InfoBar error = ErrorNotice();
    private readonly Button save;
    private bool working;

    public PresetEditorSheet(MainViewModel model, LibraryPresetCatalog.Preset? existing, Action saved) : base(model, 780, 720)
    {
        this.existing = existing;
        this.saved = saved;
        name = Named(new TextBox { Watermark = "e.g. EX1", Text = existing?.Name }, "Name");
        designer = Named(new TextBox { Watermark = "Optional", Text = existing?.Designer }, "Designer");
        source = Named(new TextBox { Watermark = "Optional: where the lengths come from, e.g. the build guide", Text = existing?.Source },
            "Source");
        foreach (var variant in existing?.Variants ?? [])
            models.Add(new DraftModel
            {
                Key = variant.Id, Label = variant.Label, Model = variant.Model, Length = variant.OverallLength,
                Calibers = variant.Calibers.Select(c => new DraftCaliber { Value = c.Value, Label = c.Label }).ToList()
            });
        if (models.Count == 0) models.Add(new DraftModel());

        var header = Stack(6, Secondary("PRESETS", 12, true), ViewParts.Text(existing is null ? "New preset" : $"Edit {existing.Name}", 22, true),
            Secondary("One design and its models, so a batch of Form 1s starts from the same lengths and calibers."));
        if (existing?.Origin == "shared")
            header.Children.Add(ViewParts.Notice(InfoBarSeverity.Informational,
                "This preset comes with NFA Desk. Saving makes your own copy, which replaces it until you delete your copy."));

        var fields = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12, RowSpacing = 10 };
        AddRow(fields, FieldLabel("Name"), name);
        AddRow(fields, FieldLabel("Designer"), designer);
        AddRow(fields, FieldLabel("Source"), source);
        RenderModels();
        var body = Stack(16, fields, Secondary("MODELS", 12, true), modelCards,
            ViewParts.Button("Add model", () => { models.Add(new DraftModel()); RenderModels(); }));

        save = ViewParts.Button("Save preset", () => _ = SaveAsync(), accent: true);
        save.IsDefault = true;
        save.IsEnabled = !string.IsNullOrWhiteSpace(name.Text);
        name.TextChanged += (_, _) => save.IsEnabled = !working && !string.IsNullOrWhiteSpace(name.Text);
        Content = Layout(header, Scroll(body),
            Stack(8, problems, error, Footer(Secondary("Saved to your data folder (data/presets/).", 12), CloseButton(), save)));
        ShowText(error, null);
    }

    protected override bool PreventClose => working;

    private void RenderModels()
    {
        modelCards.Children.Clear();
        foreach (var draft in models) modelCards.Children.Add(ModelCard(draft));
    }

    private Control ModelCard(DraftModel draft)
    {
        var label = Field("Label", "e.g. 9mm, 1/2x28 mount", draft.Label, text => draft.Label = text);
        var model = Field("Model name on the forms", "e.g. EX1 9MM", draft.Model, text => draft.Model = text);
        var length = Field("Overall length (in)", "e.g. 6.62", draft.Length, text => draft.Length = text);
        var remove = ViewParts.Button("Remove model", () => { models.Remove(draft); RenderModels(); });
        remove.IsEnabled = models.Count > 1;
        remove.VerticalAlignment = VerticalAlignment.Bottom;
        var top = new Grid { ColumnDefinitions = new("*,*,140,Auto"), ColumnSpacing = 10 };
        AddRow(top, label, model, length, remove);

        var calibers = Stack(8);
        foreach (var caliber in draft.Calibers)
        {
            var value = Named(new TextBox { Watermark = "On the form, e.g. 9", Text = caliber.Value }, "Caliber on the form");
            value.TextChanged += (_, _) => caliber.Value = value.Text ?? "";
            var shown = Named(new TextBox { Watermark = "Shown in the picker, e.g. 9mm Luger", Text = caliber.Label }, "Caliber name");
            shown.TextChanged += (_, _) => caliber.Label = shown.Text ?? "";
            var drop = ViewParts.Button("Remove", () => { draft.Calibers.Remove(caliber); RenderModels(); });
            drop.IsEnabled = draft.Calibers.Count > 1;
            var row = new Grid { ColumnDefinitions = new("180,*,Auto"), ColumnSpacing = 10 };
            AddRow(row, value, shown, drop);
            calibers.Children.Add(row);
        }
        return Card(Stack(10, top, Label("Calibers (the first is the default)", strong: true), calibers,
            ViewParts.Button("Add caliber", () => { draft.Calibers.Add(new DraftCaliber()); RenderModels(); })));
    }

    private static Control Field(string title, string watermark, string text, Action<string> changed)
    {
        var box = Named(new TextBox { Watermark = watermark, Text = text }, title);
        box.TextChanged += (_, _) => changed(box.Text ?? "");
        return Stack(4, Label(title, size: 12, strong: true), box);
    }

    private async Task SaveAsync()
    {
        if (working) return;
        working = true;
        IsEnabled = false;
        ShowText(error, null);
        try
        {
            var preset = new
            {
                Name = name.Text ?? "", Designer = designer.Text ?? "", Source = source.Text ?? "",
                Variants = models.Select(m => new
                {
                    Id = m.Key, m.Label, m.Model, OverallLength = m.Length,
                    Calibers = m.Calibers.Select(c => new { c.Value, c.Label }).ToArray()
                }).ToArray()
            };
            var result = await Model.EngineAsync<SaveResult>("preset_save", new { Preset = preset, Replaces = existing?.Id ?? "" });
            problems.Children.Clear();
            foreach (var problem in result.Problems) problems.Children.Add(ViewParts.Notice(InfoBarSeverity.Warning, problem));
            if (result.Saved)
            {
                working = false;
                saved();
                Close();
                return;
            }
        }
        catch (Exception ex) { ShowText(error, ex.Message); }
        working = false;
        IsEnabled = true;
    }
}
