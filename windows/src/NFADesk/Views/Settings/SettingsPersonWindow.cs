using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NFADesk.Core;
using NFADesk.ViewModels;
using NFADesk.ViewModels.Settings;
using static NFADesk.Views.SettingsFields;

namespace NFADesk.Views;

internal sealed class SettingsPersonWindow : Window
{
    internal sealed record Result(JSONValue Person, string Copy);

    private readonly MainViewModel model;
    private readonly SettingsOptions options;
    private readonly SettingsFields fields;
    private readonly JSONValue original;
    private readonly string originalCopy;
    private readonly ScrollViewer scroll = new();
    private JSONValue person;
    private string copy;
    private bool busy;
    private bool confirming;
    private bool allowClose;
    private Dictionary<string, JSONValue> answers = [];
    private string? error;
    private readonly FluentAvalonia.UI.Controls.InfoBar errorLabel = FilingControls.ErrorNotice();

    public SettingsPersonWindow(MainViewModel model, SettingsOptions options, JSONValue person, string copy)
    {
        this.model = model;
        this.options = options;
        this.person = original = person;
        this.copy = originalCopy = copy;
        fields = new(this, model, SetError);
        Title = "Responsible person";
        Width = 640;
        Height = 720;
        MinWidth = 460;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var heading = ViewParts.Text(Title, 22, true);
        heading.Margin = new Thickness(0, 0, 0, 14);
        DockPanel.SetDock(heading, Dock.Top);
        var cancel = ViewParts.Button("Cancel", Close);
        cancel.IsCancel = true;
        var footer = ViewParts.Row(cancel, ViewParts.Button("Done", () =>
        {
            allowClose = true;
            Close(new Result(this.person, this.copy));
        }, accent: true));
        footer.Margin = new Thickness(0, 14, 0, 0);
        footer.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(errorLabel, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(24), Children = { heading, footer, errorLabel, ViewParts.Card(scroll) } };
        Closing += (_, args) =>
        {
            if (allowClose || !busy && !confirming && this.person == original && this.copy == originalCopy) return;
            args.Cancel = true;
            if (!busy && !confirming) Dispatcher.UIThread.Post(async () => await ConfirmCloseAsync());
        };
        Rebuild();
    }

    private async Task ConfirmCloseAsync()
    {
        if (confirming || busy) return;
        confirming = true;
        try
        {
            if (!await ViewParts.ConfirmAsync(this, "Discard this person's changes?", "", "Keep Editing", "Discard Changes"))
                return;
            allowClose = true;
            Close();
        }
        finally { confirming = false; }
    }

    private void SetError(string? message)
    {
        error = message;
        FilingControls.ShowText(errorLabel, error);
    }

    private void Rebuild()
    {
        var offset = scroll.Offset;
        var template = person.At("template")?.Text;
        var savedPath = !string.IsNullOrEmpty(template) && model.Workspace is { } workspace
            ? Path.Combine(workspace, "forms", template) : null;
        var content = Stack(fields.Person(() => person, value => person = value, options, full: true),
            PersonFile("Fingerprint .eft", "eft", ["eft"]), PersonFile("Photo", "photo", ["jpg", "jpeg", "png"]),
            fields.File("Their signed 5320.23 PDF", () => copy, value => copy = value, ["pdf"], ReadCopyAsync,
                savedPath: savedPath, status: selection => selection.Length == 0 && System.IO.File.Exists(savedPath)
                    ? new("Saved template", true) : null));
        if (answers.Count > 0)
            content.Children.Add(ViewParts.Button($"Fill in {ViewParts.Count(answers.Count, "answer")} read from it", () =>
            {
                person = SettingsTemplate.Apply(person, answers, exists: true);
                answers = [];
                Rebuild();
            }));
        scroll.Content = content;
        SetError(error);
        Dispatcher.UIThread.Post(() => scroll.Offset = offset, DispatcherPriority.Loaded);
    }

    private Control PersonFile(string label, string path, string[] extensions) =>
        fields.File(label, () => person.At(path)?.Text ?? "",
            value => person = person.Set(path, JSONValue.String(value)), extensions);

    private async Task ReadCopyAsync(string path)
    {
        copy = path;
        busy = true;
        if (Content is Control body) body.IsEnabled = false;
        answers = [];
        try
        {
            answers = await SettingsForm.ReadTemplateAsync(model, path, person: true);
            SetError(null);
        }
        catch (Exception ex) { SetError(ex.Message); }
        finally
        {
            busy = false;
            if (Content is Control panel) panel.IsEnabled = true;
            Rebuild();
        }
    }
}
