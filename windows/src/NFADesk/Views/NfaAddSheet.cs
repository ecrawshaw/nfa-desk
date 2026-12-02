using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using NFADesk.ViewModels;
using static NFADesk.Views.FilingControls;

namespace NFADesk.Views;

public sealed class NfaAddSheet : FilingSheet
{
    private sealed record AddResult(string Added);

    private readonly FilingNfaDraft draft = new();
    private readonly FilingPreview<FilingNfaDraft.Check> preview = new();
    private readonly Grid form = new() { ColumnDefinitions = new("145,*"), ColumnSpacing = 14, RowSpacing = 9 };
    private readonly Dictionary<string, SelectableTextBlock> fieldErrors = [];
    private readonly SelectableTextBlock serverError = Label(null, ErrorBrush);
    private readonly SelectableTextBlock error = Label(null, ErrorBrush);
    private readonly TextBlock unit = FieldLabel("Caliber");
    private readonly Button add;
    private readonly Button cancel;
    private bool saving;
    private bool closed;
    private string? saveError;

    public NfaAddSheet(MainViewModel model) : base(model, 700, 720)
    {
        var kind = Picker(FilingNfaDraft.Kinds, value => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value.ToLowerInvariant()), "Type");
        kind.SelectedIndex = 0;
        kind.SelectionChanged += (_, _) =>
        {
            if (kind.SelectedItem is not string selected) return;
            draft["type"] = selected;
            unit.Text = draft.Unit;
            RefreshPreview();
        };
        var typeError = fieldErrors["type"] = Label(null, ErrorBrush, 12);
        AddRow(form, FieldLabel("Type"), Stack(2, kind, typeError));
        AddField("serial_number", "Serial number", "exactly as engraved");
        AddField("mfr_name", "Manufacturer", "as marked, e.g. AERO PRECISION");
        AddField("mfr_address", "City and state", "as marked, e.g. TACOMA, WA");
        AddField("mfr_country", "Country", "");
        AddField("model", "Model", "as engraved; none marked: the maker's model name, or N/A");
        AddField("caliber", "Caliber", "one only, e.g. 5.56 or 12", fieldLabel: unit);
        AddField("barrel_length", "Barrel length (in)", "bolt closed, rod to the bolt face");
        AddField("overall_length", "Overall length (in)", "stock fully extended");
        AddField("description", "Description", "optional, 120 max; MULTI receiver: RECEIVER MARKED MULTI");
        AddField("photo", "Markings photo", "optional JPG/PDF up to 3 MB", chooseFile: true);
        var otherError = fieldErrors["other"] = Label(null, ErrorBrush);
        AddRow(form, new TextBlock(), otherError);

        cancel = CloseButton();
        add = ViewParts.Button("Add to the queue", () => _ = SaveAsync(), accent: true);
        Content = Layout(Stack(12, ViewParts.Text("Add an SBR, SBS or AOW", 22, true),
            Secondary("Everything comes from the receiver's markings: model and serial exactly as engraved, ONE caliber. When you file, the manufacturer is found in eForms' list by name."),
            serverError), Scroll(form), Stack(8, error, Footer(null, cancel, add)), 14);
        preview.Changed += Render;
        AttachedToVisualTree += (_, _) => RefreshPreview();
        DetachedFromVisualTree += (_, _) => { closed = true; preview.Invalidate(); };
        Render();
    }

    protected override bool PreventClose => saving;

    private void AddField(string key, string label, string hint, TextBlock? fieldLabel = null, bool chooseFile = false)
    {
        var input = Named(new TextBox { Text = draft[key], Watermark = hint }, label);
        if (fieldLabel is not null)
            fieldLabel.PropertyChanged += (_, args) =>
            {
                if (args.Property == TextBlock.TextProperty) Named(input, draft.Unit);
            };
        input.TextChanging += (_, _) =>
        {
            draft[key] = input.Text ?? "";
            RefreshPreview();
        };
        var issue = fieldErrors[key] = Label(null, ErrorBrush, 12);
        Control control = input;
        if (chooseFile)
        {
            var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6 };
            AddRow(row, input, ViewParts.Button("Choose…", () => _ = ChoosePhotoAsync(input)));
            control = row;
        }
        AddRow(form, fieldLabel ?? FieldLabel(label), Stack(2, control, issue));
    }

    private async Task ChoosePhotoAsync(TextBox input)
    {
        if (Dialog is not { } dialog) return;
        try
        {
            var files = await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Markings photo", AllowMultiple = false, FileTypeFilter =
                [
                    new FilePickerFileType("JPG, PNG or PDF")
                    {
                        Patterns = ["*.jpg", "*.jpeg", "*.png", "*.pdf"],
                        AppleUniformTypeIdentifiers = ["public.jpeg", "public.png", "com.adobe.pdf"]
                    }
                ]
            });
            if (!closed && files.FirstOrDefault()?.TryGetLocalPath() is { } path) input.Text = path;
        }
        catch (Exception ex)
        {
            saveError = ex.Message;
            Render();
        }
    }

    private void RefreshPreview()
    {
        if (saving || closed) return;
        var parameters = draft.Parameters();
        _ = preview.RefreshAsync(TimeSpan.FromMilliseconds(300),
            () => Model.EngineAsync<FilingNfaDraft.Check>("nfa_preview", parameters));
    }

    private void Render()
    {
        form.IsEnabled = cancel.IsEnabled = !saving;
        add.Content = saving ? "Adding…" : "Add to the queue";
        add.IsEnabled = draft.CanAdd(preview, saving);
        var errors = draft.VisibleErrors(preview.Value);
        foreach (var (key, label) in fieldErrors) ShowText(label, errors.GetValueOrDefault(key));
        ShowText(serverError, preview.Value?.ServerProblem);
        ShowText(error, saveError ?? preview.Error);
    }

    private async Task SaveAsync()
    {
        if (!draft.CanAdd(preview, saving)) return;
        var parameters = draft.Parameters();
        saving = true;
        saveError = null;
        Render();
        try
        {
            var result = await Model.EngineAsync<AddResult>("nfa_add", parameters);
            Model.DidWrite($"Added {result.Added}");
            saving = false;
            Close();
        }
        catch (Exception ex)
        {
            saving = false;
            saveError = ex.Message;
            Render();
        }
    }
}
