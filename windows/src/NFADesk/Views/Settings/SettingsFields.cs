using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using FluentAvalonia.UI.Controls;
using NFADesk.Core;
using NFADesk.ViewModels;
using NFADesk.ViewModels.Settings;

namespace NFADesk.Views;

internal sealed class SettingsFields(Control host, MainViewModel model, Action<string> showError)
{
    public static StackPanel Stack(params Control[] children)
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.AddRange(children);
        return panel;
    }

    public static StackPanel Group(string title, params Control[] children)
    {
        var panel = Stack(ViewParts.BodyStrong(title));
        panel.Margin = new Thickness(0, 0, 0, 8);
        panel.Children.AddRange(children);
        return panel;
    }

    public static SelectableTextBlock Selectable(string? text, IBrush? color = null)
    {
        var label = ViewParts.TextOf(new SelectableTextBlock(), text, "body");
        if (color is not null) ViewParts.ApplyTone(label, color);
        return label;
    }

    public static TextBlock Note(string text) => ViewParts.Caption(text);

    public static Button AsyncButton(string label, Func<Task> work, bool accent = false) =>
        ViewParts.Button(label, async () => await work(), accent);

    public static DockPanel Trailing(Control main, params Control[] trailing)
    {
        var tail = ViewParts.Row(trailing);
        tail.Margin = new Thickness(8, 0, 0, 0);
        tail.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(tail, Dock.Right);
        return new DockPanel { Children = { tail, main } };
    }

    public static Control Labeled(string title, Control field)
    {
        AutomationProperties.SetName(field, title);
        return new StackPanel { Spacing = 4, Children = { ViewParts.BodyStrong(title), field } };
    }

    public static TextBox Input(string value, Action<string> change, bool uppercase = false, bool multiline = false)
    {
        var input = new TextBox { Text = value, AcceptsReturn = multiline, MinWidth = 100 };
        if (multiline)
        {
            input.MinHeight = 80;
            input.TextWrapping = TextWrapping.Wrap;
        }
        input.PropertyChanged += (_, args) =>
        {
            if (args.Property != TextBox.TextProperty) return;
            var updated = input.Text ?? "";
            var normalized = uppercase ? updated.ToUpperInvariant() : updated;
            if (updated != normalized)
            {
                var caret = input.CaretIndex;
                input.Text = normalized;
                input.CaretIndex = Math.Min(caret, normalized.Length);
                return;
            }
            change(normalized);
        };
        return input;
    }

    public static Control Field(string title, Func<string> get, Action<string> set, bool uppercase = false) =>
        Labeled(title, Input(get(), set, uppercase));

    public static Control Field(SettingsForm form, string title, string path, bool uppercase = false) =>
        Field(title, () => form.Text(path), value => form.SetText(path, value), uppercase);

    public static CheckBox Toggle(string title, bool value, Action<bool> change)
    {
        var box = new CheckBox { Content = ViewParts.Text(title), IsChecked = value };
        AutomationProperties.SetName(box, title);
        box.IsCheckedChanged += (_, _) => change(box.IsChecked == true);
        return box;
    }

    public static Control Picker(string title, string current, IEnumerable<string> choices, Action<string> set)
    {
        var placeholder = title == "Suffix" ? "(none)" : "Choose…";
        var items = choices.Where(choice => choice.Length != 0).Distinct().ToList();
        if (current.Length != 0 && !items.Contains(current)) items.Insert(0, current);
        items.Insert(0, placeholder);
        var picker = new ComboBox { ItemsSource = items, SelectedIndex = current.Length == 0 ? 0 : items.IndexOf(current) };
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex >= 0) set(picker.SelectedIndex == 0 ? "" : (string)picker.SelectedItem!);
        };
        return Labeled(title, picker);
    }

    public static Control Segments(string title, string current, (string Label, string Value)[] choices, Action<string> set)
    {
        var group = Guid.NewGuid().ToString();
        var row = ViewParts.Row();
        AutomationProperties.SetName(row, title);
        foreach (var (label, value) in choices)
        {
            var choice = new RadioButton { Content = label, GroupName = group, IsChecked = value == current };
            choice.IsCheckedChanged += (_, _) => { if (choice.IsChecked == true) set(value); };
            row.Children.Add(choice);
        }
        return row;
    }

    public static Control Applicant(SettingsForm form, string title, Action refresh) =>
        Labeled(title, Segments(title, form.IsTrust ? "trust" : "individual", [("Trust", "trust"), ("Individual", "individual")],
            value => { form.SetText("applicant_type", value); refresh(); }));

    public static Control Question(SettingsForm form, string path, SettingsOptions.Question question, Action update) =>
        Stack(ViewParts.Text($"{question.Id}  {question.Text}"),
            Segments(question.Id, form.Answer(path, question.Id), [("No", "No"), ("Yes", "Yes")],
                value => { form.Answer(path, question.Id, value); update(); }));

    public async Task<string?> PickFileAsync(string[] extensions, string title = "Choose a file")
    {
        if (TopLevel.GetTopLevel(host) is not { } window) return null;
        try
        {
            var picked = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title, AllowMultiple = false,
                FileTypeFilter = extensions.Length == 0 ? [FilePickerFileTypes.All] :
                    [new FilePickerFileType(string.Join(", ", extensions.Select(ext => "." + ext)))
                    { Patterns = extensions.Select(ext => "*." + ext).ToArray() }]
            });
            return picked.FirstOrDefault()?.TryGetLocalPath();
        }
        catch (Exception ex) { showError(ex.Message); return null; }
    }

    public Control Link(string title, string path) => ViewParts.Button(title, () =>
    {
        if (!Uri.TryCreate(path, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) return;
        TryOpen(() => Platform.Open(Platform.Current.OpenPath(uri.AbsoluteUri)));
    });

    public void Reveal(string path) =>
        TryOpen(() => Platform.Open(Platform.Current.RevealPath(ResolvePath(path, model.Workspace))));

    internal static string ResolvePath(string path, string? workspace)
    {
        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith(@"~\", StringComparison.Ordinal))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return path.Length == 1 ? home : Path.GetFullPath(Path.Combine(home, path[2..]));
        }
        return Path.GetFullPath(path, workspace ?? Environment.CurrentDirectory);
    }

    private void TryOpen(Action action)
    {
        try { action(); }
        catch (Exception ex) { showError(ex.Message); }
    }

    public Control File(SettingsForm form, string title, string path, params string[] extensions) =>
        File(title, () => form.Text(path), value => form.SetText(path, value), extensions);

    public Control File(string title, Func<string> get, Action<string> set, string[] extensions,
        Func<string, Task>? chosen = null, TextBlock? validation = null, Func<Task<string?>>? pick = null)
    {
        var show = ViewParts.Button("Show", () => Reveal(get()));
        var file = ViewParts.BodyStrong(null);
        var status = validation ?? ViewParts.Caption(null);
        var details = new StackPanel { Spacing = 4, Children = { file, status } };
        var icon = new SymbolIcon { Symbol = Symbol.Document, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(icon, Dock.Left);
        var chip = ViewParts.Card(new DockPanel { Children = { icon, details } }, 8);
        void Refresh(string path)
        {
            string? resolved = null;
            try { if (path.Length != 0) resolved = ResolvePath(path, model.Workspace); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { }
            file.Text = path.Length == 0 ? "No file selected" : Path.GetFileName(path);
            show.IsEnabled = path.Length > 0;
            if (validation is null)
            {
                var exists = resolved is not null && System.IO.File.Exists(resolved);
                status.Text = path.Length == 0 ? "Choose a file to check it" : exists ? "✓  File found" : "⚠  Missing";
                status.Classes.Set("success-text", exists);
                status.Classes.Set("warning-text", path.Length > 0 && !exists);
            }
            ToolTip.SetTip(chip, resolved ?? (path.Length == 0 ? null : path));
        }
        async Task Apply(string path, bool picked)
        {
            set(path);
            Refresh(path);
            if (picked && chosen is not null) await chosen(path);
        }
        Refresh(get());
        var choose = AsyncButton("Choose…", async () =>
        {
            if (await (pick is null ? PickFileAsync(extensions, title) : pick()) is { } path)
                await Apply(path, picked: true);
        });
        var edit = new Button { Content = "…" };
        AutomationProperties.SetName(edit, $"Edit path for {title}");
        ToolTip.SetTip(edit, "Edit path…");
        var flyout = new Flyout();
        var input = new TextBox { Watermark = "Enter a file path", MinWidth = 280 };
        AutomationProperties.SetName(input, title);
        var apply = AsyncButton("Apply", async () =>
        {
            await Apply(input.Text ?? "", picked: false);
            flyout.Hide();
        }, accent: true);
        flyout.Content = Stack(ViewParts.BodyStrong("Edit path"), input, apply);
        flyout.Opening += (_, _) => { input.Text = ""; ToolTip.SetTip(input, get()); };
        flyout.Opened += (_, _) => input.Focus();
        edit.Flyout = flyout;
        return Labeled(title, Trailing(chip, choose, show, edit));
    }

    public Control Person(Func<JSONValue> get, Action<JSONValue> set, SettingsOptions options, bool full)
    {
        string Read(string path) => get().At(path)?.Text ?? "";
        void Write(string path, string text) => set(get().Set(path, JSONValue.String(text)));
        Control PersonField(string title, string path, bool uppercase = false) =>
            Field(title, () => Read(path), value => Write(path, value), uppercase);
        Control PersonPicker(string title, string path, string[] choices) =>
            Picker(title, Read(path), choices, value => Write(path, value));

        var body = Stack();
        if (full)
            body.Children.AddRange([PersonField("Title", "title"), PersonField("First name", "first_name"),
                PersonField("Middle name", "middle_name"), PersonField("Last name", "last_name"),
                PersonPicker("Suffix", "suffix", options.Suffixes), PersonField("Email", "email")]);
        body.Children.AddRange([PersonField("Date of birth (MM/DD/YYYY)", "dob"),
            PersonPicker("Sex", "sex", options.Sexes)]);
        var races = Stack();
        foreach (var race in options.Races)
            races.Children.Add(Toggle(race, SettingsForm.Races(get().At("race")).Contains(race),
                selected => set(SettingsForm.SetRace(get(), race, selected))));
        body.Children.Add(Labeled("Race / ethnicity", races));
        var birth = new ContentControl();
        void ShowBirth(bool us) => birth.Content = us
            ? PersonPicker("State of birth", "place_of_birth.state", options.States)
            : PersonField("Country of birth", "place_of_birth.country", uppercase: true);
        var bornInUs = SettingsForm.BornInUs(get());
        ShowBirth(bornInUs);
        body.Children.AddRange([Toggle("Born in the US", bornInUs, us =>
        {
            set(SettingsForm.SetBirthMode(get(), us));
            ShowBirth(us);
        }), birth]);
        if (full)
            body.Children.AddRange([PersonField("Home street", "home_address.street"), PersonField("Home ZIP", "home_address.zip"),
                PersonField("Home city", "home_address.city")]);
        body.Children.Add(PersonPicker("State of residence", "home_address.state", options.States));
        return body;
    }

    public static Control Cleo(SettingsForm form) => Stack(
        Field(form, "Department", "cleo.department"), Field(form, "Official", "cleo.official"),
        Field(form, "Title", "cleo.title"), Field(form, "Street", "cleo.address.street"),
        Field(form, "ZIP", "cleo.address.zip"), Field(form, "City", "cleo.address.city"),
        Field(form, "County (without County)", "cleo.address.county"),
        Picker("State", form.Text("cleo.address.state"), form.Options.States, state => form.SetText("cleo.address.state", state)));

    public Control Options(SettingsForm form) => Stack(FilingOptions(form), BackupFolder(form));

    public static Control FilingOptions(SettingsForm form)
    {
        CheckBox Flag(string title, string key) => Toggle(title, form.Flag(key),
            value => form.Set(key, JSONValue.Bool(value)));
        return Stack(
            Flag("Put the serial in eForms' Internal Control Number (makes the dashboard searchable by serial)", "icn_serial"),
            Flag("Make the CLEO packet right after each batch (off: Advanced > Make CLEO packets, for several batches)", "cleo_packet_after_batch"),
            Flag("Check for new versions", "update_check"));
    }

    public Control BackupFolder(SettingsForm form)
    {
        var backup = Input(form.Text("backup_folder"), value => form.SetText("backup_folder", value));
        return Labeled("Backup folder (optional: a USB drive or cloud folder)", Trailing(backup, AsyncButton("Choose…", async () =>
            {
                if (TopLevel.GetTopLevel(host) is not { } window) return;
                try
                {
                    var folders = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                    {
                        Title = "Backup folder", AllowMultiple = false
                    });
                    if (folders.FirstOrDefault()?.TryGetLocalPath() is { } folder) backup.Text = folder;
                }
                catch (Exception ex) { showError(ex.Message); }
            })));
    }

    public Control SupportingDocuments(SettingsForm form)
    {
        var list = Stack();
        IReadOnlyList<JSONValue> Docs() => form.Settings.At("docs")?.Items ?? [];
        void Rebuild()
        {
            list.Children.Clear();
            for (var i = 0; i < Docs().Count; i++)
            {
                var index = i;
                list.Children.Add(Stack(
                    File(form, "Supporting document", $"docs.{index}.path"),
                    Trailing(Field(form, "Description", $"docs.{index}.description", uppercase: true),
                        ViewParts.Button("Remove", () =>
                        {
                            form.Set("docs", JSONValue.Array(Docs().Where((_, current) => current != index)));
                            Rebuild();
                        }))));
            }
            list.Children.Add(ViewParts.Button("Add Supporting Document", () =>
            {
                var doc = SettingsForm.EmptyObject.Set("path", JSONValue.String("")).Set("description", JSONValue.String(""));
                form.Set("docs", JSONValue.Array(Docs().Append(doc)));
                Rebuild();
            }));
        }
        Rebuild();
        return list;
    }
}
