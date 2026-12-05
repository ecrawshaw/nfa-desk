using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using NFADesk.Core;
using NFADesk.ViewModels;
using NFADesk.ViewModels.Settings;

namespace NFADesk.Views;

internal sealed class SettingsFields(Control host, MainViewModel model, Action<string> showError)
{
    internal sealed class ErrorField(string key, Control input) : StackPanel
    {
        private readonly TextBlock message = ViewParts.TextOf(new TextBlock { IsVisible = false }, null, "error-text");

        public string Key => key;
        public Control Input => input;

        public void ShowErrors(IEnumerable<string> errors)
        {
            if (!Children.Contains(message)) Children.Add(message);
            message.Text = string.Join("\n", errors);
            message.IsVisible = message.Text.Length > 0;
            AutomationProperties.SetHelpText(Input, message.IsVisible ? message.Text : null);
        }
    }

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

    public static Control Labeled(string title, Control field, string? hint = null, string? key = null, Control? focus = null)
    {
        if (focus is null) AutomationProperties.SetName(field, title);
        var row = key is null ? new StackPanel() : new ErrorField(key, focus ?? field);
        row.Spacing = 4;
        var label = new StackPanel { Spacing = 2, Classes = { "field-label" }, Children = { ViewParts.BodyStrong(title) } };
        if (hint is not null) label.Children.Add(Note(hint));
        var value = new Border { Classes = { "field-value" }, Child = field };
        row.Children.Add(new Border { Classes = { "field-rule" } });
        row.Children.Add(new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("2*,3*"), RowDefinitions = new RowDefinitions("Auto,Auto"),
            Classes = { "field-layout" }, Children = { label, value }
        });
        return row;
    }

    public static TextBox Input(string value, Action<string> change, bool uppercase = false, bool multiline = false,
        string? example = null, Func<string, string>? normalize = null, Func<string, string>? store = null)
    {
        var input = new TextBox { Text = value, AcceptsReturn = multiline, MinWidth = 100, Watermark = example };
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
            change((store ?? normalize)?.Invoke(normalized) ?? normalized);
        };
        if (normalize is not null) input.LostFocus += (_, _) =>
        {
            var normalized = normalize(input.Text ?? "");
            input.Text = normalized;
            if (store is not null) change(store(normalized));
        };
        return input;
    }

    public static Control Field(string title, Func<string> get, Action<string> set, bool uppercase = false,
        string? key = null, string? hint = null, string? example = null, Func<string, string>? normalize = null) =>
        Labeled(title, Input(get(), set, uppercase, example: example, normalize: normalize), hint, key);

    public static Control Field(SettingsForm form, string title, string path, bool uppercase = false)
    {
        (string? Hint, string? Example) copy = path switch
        {
            "trust.name" => ("As printed on the trust, e.g. DOE FAMILY TRUST", null),
            "files.trust_document_desc" => (null, "e.g. SIGNED TRUST"),
            "cleo.department" => (null, "e.g. OAK COUNTY SHERIFF'S OFFICE"),
            "cleo.official" => (null, "e.g. JOHN SMITH"),
            "cleo.title" => (null, "e.g. SHERIFF"),
            "cleo.address.street" => (null, "e.g. 125 OAK ST"),
            "cleo.address.zip" => ("5 digits, e.g. 30301, or ZIP+4", null),
            "cleo.address.city" => (null, "e.g. SPRINGFIELD"),
            "cleo.address.county" => ("Leave off “County,” e.g. FULTON", null),
            "individual.upin" => ("If you have one, e.g. A1B2C3", null),
            "firearm.model" => (null, "e.g. N/A"),
            "firearm.overall_length" => (null, "e.g. 12"),
            "responsible_persons.0.title" => (null, "e.g. TRUSTEE"),
            _ => (null, "e.g. TRUST AMENDMENT")
        };
        return Field(title, () => form.Text(path), value => form.SetText(path, value), uppercase, path, copy.Hint, copy.Example,
            normalize: path == "cleo.address.zip" ? SetupInput.Zip : null);
    }

    public static CheckBox Toggle(string title, bool value, Action<bool> change)
    {
        var box = new CheckBox { Content = ViewParts.Text(title), IsChecked = value };
        AutomationProperties.SetName(box, title);
        box.IsCheckedChanged += (_, _) => change(box.IsChecked == true);
        return box;
    }

    public static Control ToggleRow(string title, bool value, Action<bool> change, string? hint = null)
    {
        var toggle = Toggle(title, value, change);
        toggle.Content = null;
        return Labeled(title, toggle, hint);
    }

    public static Control Picker(string title, string current, IEnumerable<string> choices, Action<string> set,
        string? hint = null, string? key = null)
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
        return Labeled(title, picker, hint, key);
    }

    private static Control StateField(string title, string current, string[] states, Action<string> set, string? key)
    {
        var input = Input(SetupInput.State(current), set, example: "e.g. GA", normalize: SetupInput.State,
            store: SetupInput.StateName);
        var list = new ListBox { ItemsSource = states, MaxHeight = 280, MinWidth = 210 };
        var flyout = new Flyout { Content = list, Placement = PlacementMode.BottomEdgeAlignedRight };
        var choose = new DropDownButton
        {
            Flyout = flyout, Padding = new Thickness(8)
        };
        AutomationProperties.SetName(choose, $"Choose {title.ToLowerInvariant()}");
        void Select(string name)
        {
            input.Text = SetupInput.State(name);
            flyout.Hide();
            input.Focus();
        }
        flyout.Opened += (_, _) =>
        {
            list.SelectedItem = SetupInput.StateName(input.Text ?? "");
            list.Focus();
        };
        list.KeyDown += (_, args) =>
        {
            if (args.Key != Key.Enter || list.SelectedItem is not string name) return;
            args.Handled = true;
            Select(name);
        };
        list.AddHandler(InputElement.PointerReleasedEvent, (_, args) =>
        {
            if (args.Source is Visual visual &&
                visual.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.Content is string name)
                Select(name);
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        input.InnerRightContent = choose;
        return Labeled(title, input, "Use a name or abbreviation, e.g. Georgia or GA", key);
    }

    public static Control Segments(string title, string current, (string Label, string Value)[] choices, Action<string> set,
        bool segmented = false)
    {
        var group = Guid.NewGuid().ToString();
        var row = ViewParts.Row();
        AutomationProperties.SetName(row, title);
        foreach (var (label, value) in choices)
        {
            var choice = new RadioButton { Content = label, GroupName = group, IsChecked = value == current };
            choice.Classes.Set("segment", segmented);
            choice.IsCheckedChanged += (_, _) => { if (choice.IsChecked == true) set(value); };
            row.Children.Add(choice);
        }
        if (!segmented) return row;
        row.Spacing = 2;
        return new Border { Child = row, Classes = { "segments" } };
    }

    public static Control Applicant(SettingsForm form, string title, Action refresh) =>
        Labeled(title, Segments(title, form.IsTrust ? "trust" : "individual", [("Trust", "trust"), ("Individual", "individual")],
            value => { form.SetText("applicant_type", value); refresh(); }, segmented: true), "Choose Trust if your trust is the applicant.");

    public static Control Question(SettingsForm form, string path, SettingsOptions.Question question, Action update,
        bool inline = false)
    {
        var choices = (StackPanel)Segments(question.Id, form.Answer(path, question.Id), [("No", "No"), ("Yes", "Yes")],
            value => { form.Answer(path, question.Id, value); update(); });
        if (inline)
        {
            choices.HorizontalAlignment = HorizontalAlignment.Right;
            return Labeled($"{question.Id}  {question.Text}", choices, key: $"{path}.{question.Id}", focus: choices.Children[0]);
        }
        return new ErrorField($"{path}.{question.Id}", choices.Children[0])
        {
            Spacing = 4, Children = { ViewParts.Text($"{question.Id}  {question.Text}"), choices }
        };
    }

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
        File(title, () => form.Text(path), value => form.SetText(path, value), extensions, key: path);

    public void SetDocument(DocumentChip chip, string path, DocumentChip.Status? status = null)
    {
        string? resolved = null;
        try { if (path.Length != 0) resolved = ResolvePath(path, model.Workspace); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { }
        var fallback = path.Length == 0 ? new DocumentChip.Status("Choose a file to check it") :
            System.IO.File.Exists(resolved) ? new("File found", true) : new("Missing", false);
        chip.SetFile(path, resolved, status ?? fallback);
    }

    public Control File(string title, Func<string> get, Action<string> set, string[] extensions,
        Func<string, Task>? chosen = null, Action<DocumentChip>? track = null, Func<Task<string?>>? pick = null, string? key = null,
        string? savedPath = null, Func<string, DocumentChip.Status?>? status = null)
    {
        string DisplayPath(string selection) => selection.Length == 0 ? savedPath ?? "" : selection;
        var choose = new Button { Content = "Choose…" };
        AutomationProperties.SetName(choose, $"Choose {title}");
        var edit = new Button { Content = "…" };
        AutomationProperties.SetName(edit, $"Edit path for {title}");
        ToolTip.SetTip(edit, "Edit path…");
        var chip = new DocumentChip(choose, Reveal, edit);
        void Refresh(string selection)
        {
            var path = DisplayPath(selection);
            choose.Content = path.Length == 0 ? "Choose…" : "Replace…";
            SetDocument(chip, path, status?.Invoke(selection));
        }
        async Task Apply(string path, bool picked)
        {
            set(path);
            Refresh(path);
            if (picked && chosen is not null) await chosen(path);
        }
        choose.Click += async (_, _) =>
        {
            if (await (pick is null ? PickFileAsync(extensions, title) : pick()) is { } path)
                await Apply(path, picked: true);
        };
        Refresh(get());
        track?.Invoke(chip);
        var (hint, example) = extensions.FirstOrDefault() switch
        {
            "jpg" => ("JPG or PNG", "passport-photo.jpg"),
            "eft" => ("EFT file", "fingerprints.eft"),
            "pdf" when title.Contains("trust", StringComparison.OrdinalIgnoreCase) => ("PDF", "signed-trust.pdf"),
            "pdf" => ("PDF", "signed-5320-23.pdf"),
            _ => ("", "trust-amendment.pdf")
        };
        var flyout = new Flyout();
        var input = new TextBox { Watermark = $@"e.g. C:\Documents\{example}", MinWidth = 280 };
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
        return Labeled(title, chip,
            hint.Length > 0 ? $"{hint}, e.g. {example}" : $"For example, {example}", key, choose);
    }

    public Control Person(Func<JSONValue> get, Action<JSONValue> set, SettingsOptions options, bool full,
        string? prefix = null, bool sections = false, bool inline = false)
    {
        string Read(string path) => get().At(path)?.Text ?? "";
        void Write(string path, string text) => set(get().Set(path, JSONValue.String(text)));
        string? Key(string path) => prefix is null ? null : $"{prefix}.{path}";
        Control PersonField(string title, string path, string? example = null, bool uppercase = false,
            string? hint = null, Func<string, string>? normalize = null) =>
            Field(title, () => Read(path), value => Write(path, value), uppercase, Key(path), hint, example, normalize);
        Control PersonPicker(string title, string path, string[] choices, string hint) =>
            Picker(title, Read(path), choices, value => Write(path, value), hint, Key(path));
        Control PersonState(string title, string path) =>
            StateField(title, Read(path), options.States, value => Write(path, value), Key(path));

        var body = Stack();
        if (full)
        {
            Control[] name =
            [
                PersonField("Title", "title", "e.g. TRUSTEE"), PersonField("First name", "first_name", "e.g. JANE"),
                PersonField("Middle name", "middle_name", "e.g. MARIE"), PersonField("Last name", "last_name", "e.g. DOE"),
                PersonPicker("Suffix", "suffix", options.Suffixes, "If part of your name, e.g. Jr."),
                PersonField("Email", "email", "e.g. jane.doe@example.com")
            ];
            if (sections)
            {
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,16,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto") };
                for (var index = 0; index < name.Length; index++)
                {
                    Grid.SetColumn(name[index], index % 2 * 2);
                    Grid.SetRow(name[index], index / 2);
                    name[index].Margin = new Thickness(0, 0, 0, 8);
                    grid.Children.Add(name[index]);
                }
                body.Children.Add(Group("Name and contact", grid));
            }
            else body.Children.AddRange(name);
        }
        var birthDetails = sections ? Group("Birth and citizenship") : body;
        birthDetails.Children.AddRange([PersonField("Date of birth", "dob", hint: "MM/DD/YYYY, e.g. 04/15/1980",
                normalize: value => SetupInput.Date(value, DateTime.Today.Year)),
            PersonPicker("Sex", "sex", options.Sexes, "Choose the entry on your documents, e.g. Female.")]);
        var races = Stack();
        foreach (var race in options.Races)
            races.Children.Add(Toggle(race, SettingsForm.Races(get().At("race")).Contains(race),
                selected => set(SettingsForm.SetRace(get(), race, selected))));
        birthDetails.Children.Add(Labeled("Race / ethnicity", races, "Choose all that apply, e.g. Asian.",
            Key("race"), races.Children.FirstOrDefault()));
        var birth = new ContentControl();
        void ShowBirth(bool us) => birth.Content = us
            ? PersonState("State of birth", "place_of_birth.state")
            : PersonField("Country of birth", "place_of_birth.country", "e.g. CANADA", uppercase: true);
        var bornInUs = SettingsForm.BornInUs(get());
        ShowBirth(bornInUs);
        void SetBirth(bool us)
        {
            set(SettingsForm.SetBirthMode(get(), us));
            ShowBirth(us);
        }
        const string birthHint = "Check if born in the U.S., including D.C.";
        if (inline) birthDetails.Children.Add(ToggleRow("Born in the US", bornInUs, SetBirth, birthHint));
        else birthDetails.Children.AddRange([Note(birthHint), Toggle("Born in the US", bornInUs, SetBirth)]);
        birthDetails.Children.Add(birth);
        if (sections) body.Children.Add(birthDetails);
        var address = sections ? Group("Home address") : body;
        if (full)
            address.Children.AddRange([PersonField("Home street", "home_address.street", "e.g. 128 MAPLE AVE"),
                PersonField("Home ZIP", "home_address.zip", hint: "5 digits, e.g. 30301, or ZIP+4", normalize: SetupInput.Zip),
                PersonField("Home city", "home_address.city", "e.g. SPRINGFIELD")]);
        address.Children.Add(PersonState("State of residence", "home_address.state"));
        if (sections) body.Children.Add(address);
        return body;
    }

    public static Control Cleo(SettingsForm form) => Stack(
        Field(form, "Department", "cleo.department"), Field(form, "Official", "cleo.official"),
        Field(form, "Title", "cleo.title"), Field(form, "Street", "cleo.address.street"),
        Field(form, "ZIP", "cleo.address.zip"), Field(form, "City", "cleo.address.city"),
        Field(form, "County", "cleo.address.county"),
        StateField("State", form.Text("cleo.address.state"), form.Options.States,
            state => form.SetText("cleo.address.state", state), "cleo.address.state"));

    public Control Options(SettingsForm form) => Stack(FilingOptions(form), BackupFolder(form));

    public static Control FilingOptions(SettingsForm form, bool inline = false)
    {
        Control Flag(string title, string key, string hint)
        {
            void SetFlag(bool value) => form.Set(key, JSONValue.Bool(value));
            return inline ? ToggleRow(title, form.Flag(key), SetFlag, hint) : Stack(Toggle(title, form.Flag(key), SetFlag), Note(hint));
        }
        return Stack(
            Flag("Put the serial in the eForms Internal Control Number", "icn_serial", "Search eForms by serial, e.g. DEMO-001."),
            Flag("Make a CLEO packet after each batch", "cleo_packet_after_batch", "Leave off to combine batches in Settings > Advanced."),
            Flag("Check for new versions", "update_check", "Turn on for app update alerts."));
    }

    public Control BackupFolder(SettingsForm form)
    {
        var backup = Input(form.Text("backup_folder"), value => form.SetText("backup_folder", value));
        AutomationProperties.SetName(backup, "Backup folder");
        return Labeled("Backup folder (optional)", Trailing(backup, AsyncButton("Choose…", async () =>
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
            })), @"Use a USB drive or cloud folder, e.g. E:\NFA Desk Backup", "backup_folder", backup);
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
                var key = $"docs.{index}.description";
                var description = Input(form.Text(key), value => form.SetText(key, value), uppercase: true, example: "e.g. TRUST AMENDMENT");
                AutomationProperties.SetName(description, "Description");
                var remove = ViewParts.Button("Remove", () =>
                {
                    form.Set("docs", JSONValue.Array(Docs().Where((_, current) => current != index)));
                    Rebuild();
                });
                list.Children.Add(Stack(File(form, "Supporting document", $"docs.{index}.path"),
                    Labeled("Description", Trailing(description, remove), key: key, focus: description)));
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
