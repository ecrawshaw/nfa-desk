using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NFADesk.Core;
using NFADesk.ViewModels;
using NFADesk.ViewModels.Settings;
using static NFADesk.Views.SettingsFields;

namespace NFADesk.Views;

public sealed class SettingsView : UserControl
{
    private readonly MainViewModel model;
    private readonly SettingsForm form = new();
    private readonly SettingsFields fields;
    private readonly TextBlock edited = Note("Edited");
    private readonly StackPanel status = Stack();
    private readonly ScrollViewer scroll = new();
    private readonly Button save;
    private readonly ProgressBar progress = new() { Width = 36, IsIndeterminate = true };
    private bool busy;
    private bool discardOpen;
    private bool allowClose;
    private bool restoringSection;
    private Dictionary<string, JSONValue> templateAnswers = [];
    private CleoPerson[] cleoPeople = [];
    private string? cleoWarning;
    private string? cleoError;
    private StackPanel? cleoRows;
    private Section currentSection;

    public SettingsView(MainViewModel model)
    {
        this.model = model;
        currentSection = model.Section;
        fields = new(this, model, message => { form.Error = message; UpdateStatus(); });
        form.Edited += UpdateStatus;
        save = AsyncButton("Save", SaveAsync, accent: true);
        var close = AsyncButton("Close", CloseAsync);
        close.IsCancel = true;
        var header = Trailing(ViewParts.Row(ViewParts.Text("Settings", 30, true), edited),
            close, progress, AsyncButton("Revert", RevertAsync), save);
        edited.VerticalAlignment = VerticalAlignment.Center;
        var top = Stack(header, new ScrollViewer { Content = status, MaxHeight = 160 });
        top.Margin = new Thickness(0, 0, 0, 12);
        DockPanel.SetDock(top, Dock.Top);
        Content = new DockPanel { Margin = new Thickness(24), Children = { top, scroll } };
        UpdateStatus();
    }

    internal void ConfigureHost(Window window)
    {
        window.MinWidth = 620;
        window.MinHeight = 500;
        window.Height = 700;
        window.Opened += async (_, _) => await LoadAsync();
        window.Closing += (_, args) =>
        {
            if (allowClose || !form.Dirty && !busy && !discardOpen) return;
            args.Cancel = true;
            if (busy || discardOpen) return;
            var target = args.CloseReason == WindowCloseReason.OwnerWindowClosing && window.Owner is Window owner ? owner : window;
            Dispatcher.UIThread.Post(async () =>
            {
                if (!await ConfirmDiscardAsync(window, "Discard unsaved settings?")) return;
                allowClose = true;
                target.Close();
                allowClose = false;
            });
        };
        window.KeyDown += async (_, args) =>
        {
            var modifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
            if (args.Key != Key.S || args.KeyModifiers != modifier || !save.IsEnabled || busy) return;
            args.Handled = true;
            await SaveAsync();
        };
        model.PropertyChanged += SectionChanged;
        window.Closed += (_, _) => model.PropertyChanged -= SectionChanged;
    }

    private void SectionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(MainViewModel.Section) || restoringSection) return;
        if (!form.Dirty && !busy)
        {
            currentSection = model.Section;
            return;
        }
        var destination = model.Section;
        restoringSection = true;
        model.Section = currentSection;
        restoringSection = false;
        if (!busy && !discardOpen && TopLevel.GetTopLevel(this) is Window owner)
            Dispatcher.UIThread.Post(async () =>
            {
                if (!await ConfirmDiscardAsync(owner)) return;
                await LoadAsync();
                if (form.Error is null) model.Section = destination;
            });
    }

    private async Task CloseAsync()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || busy || discardOpen) return;
        if (form.Dirty && !await ConfirmDiscardAsync(owner)) return;
        allowClose = true;
        owner.Close();
        allowClose = false;
    }

    private async Task<bool> ConfirmDiscardAsync(Window window, string title = "Discard unsaved changes?")
    {
        if (discardOpen || busy) return false;
        discardOpen = true;
        try
        {
            return await ViewParts.ConfirmAsync(window, title, "Your changes have not been saved.",
                "Keep Editing", "Discard Changes");
        }
        finally { discardOpen = false; }
    }

    private async Task RevertAsync()
    {
        if (form.Dirty && (TopLevel.GetTopLevel(this) is not Window owner || !await ConfirmDiscardAsync(owner))) return;
        await LoadAsync();
    }

    private async Task WhileBusyAsync(Func<Task> work)
    {
        if (busy) return;
        busy = true;
        UpdateStatus();
        try { await work(); }
        finally { busy = false; UpdateStatus(); }
    }

    private Task LoadAsync() => WhileBusyAsync(async () =>
    {
        await form.LoadAsync(model);
        if (form.Error is null)
        {
            templateAnswers = [];
            cleoWarning = cleoError = null;
            await ReloadCleoAsync();
        }
        Rebuild();
    });

    private Task SaveAsync() => WhileBusyAsync(async () =>
    {
        await form.SaveAsync(model);
        if (!form.Saved) return;
        templateAnswers = [];
        await ReloadCleoAsync();
        Rebuild();
    });

    private void UpdateStatus()
    {
        IsEnabled = !busy;
        progress.IsVisible = busy;
        save.IsEnabled = !busy && form.Loaded && (form.Exists || form.Accepted);
        edited.IsVisible = form.Dirty;
        status.Children.Clear();
        if (form.Error is { Length: > 0 } error) status.Children.Add(Selectable(error, Brushes.IndianRed));
        if (!form.Saved) return;
        if (form.Problems.Length == 0)
            status.Children.Add(Selectable("Settings saved", Brushes.SeaGreen));
        else
        {
            status.Children.Add(Selectable("Settings saved. These items still block filing:", Brushes.DarkOrange));
            foreach (var problem in form.Problems) status.Children.Add(Selectable(problem, Brushes.DarkOrange));
        }
    }

    private void Rebuild()
    {
        var offset = scroll.Offset;
        cleoRows = null;
        if (!form.Loaded)
        {
            scroll.Content = Stack(ViewParts.Text("Settings unavailable", 20, true),
                Note("Check setup, then choose Revert to try again."));
            return;
        }
        var body = Stack();
        if (!form.Exists)
            body.Children.Add(Group("Before you begin", Selectable(form.Options.Disclaimer),
                Toggle("I understand and accept", form.Accepted, form.Accept)));
        body.Children.Add(Group("Who files", Applicant(form, "Applicant", () =>
        {
            Rebuild();
            if (form.IsTrust && form.Exists) _ = WhileBusyAsync(ReloadCleoAsync);
        })));
        if (form.IsTrust)
        {
            body.Children.Add(TemplateSection());
            body.Children.Add(Group("Trust", Field(form, "Trust name", "trust.name"),
                Note("Exactly as on the trust document"), Field(form, "Your title", "responsible_persons.0.title")));
        }
        var you = Group("You");
        if (!form.IsTrust) you.Children.Add(Field(form, "Your title", "responsible_persons.0.title"));
        you.Children.Add(fields.Person(() => form.Person(0), person => form.Set("responsible_persons.0", person), form.Options, full: false));
        body.Children.Add(you);
        if (!form.IsTrust) body.Children.Add(IndividualSection());
        body.Children.Add(Group("CLEO", Cleo(form)));
        body.Children.Add(FirearmSection());
        var files = Group("Files", fields.File(form, "Fingerprint .eft", "files.eft", "eft"),
            fields.File(form, "Photo", "files.photo", "jpg", "jpeg", "png"));
        if (form.IsTrust)
            files.Children.AddRange([fields.File(form, "Trust document PDF", "files.trust_document", "pdf"),
                Field(form, "Trust document description", "files.trust_document_desc")]);
        files.Children.Add(fields.SupportingDocuments(form));
        body.Children.Add(files);
        if (form.IsTrust)
        {
            body.Children.Add(PeopleSection());
            if (form.Exists)
            {
                cleoRows = Stack();
                body.Children.Add(Group("CLEO copies of the 5320.23 (optional)",
                    Note("The generator makes a CLEO copy along with the ATF copy. With it, each batch ends with one PDF to mail to your CLEO (no serials on it). Saved right away."),
                    cleoRows));
                UpdateCleoRows();
            }
        }
        body.Children.Add(Group("Options", fields.Options(form)));
        scroll.Content = body;
        Dispatcher.UIThread.Post(() => scroll.Offset = offset, DispatcherPriority.Loaded);
    }

    private Control TemplateSection()
    {
        var selected = form.NewTemplate.Length > 0 ? $"New template selected: {form.NewTemplate}" :
            form.TemplateExists ? "Template exists" : "No template selected";
        var section = Group("Your 5320.23 template", ViewParts.Text(selected), AsyncButton("Choose PDF…", async () =>
        {
            if (await fields.PickFileAsync(["pdf"]) is not { } path) return;
            await WhileBusyAsync(async () =>
            {
                form.SelectTemplate(0, path);
                templateAnswers = [];
                try
                {
                    templateAnswers = await SettingsForm.ReadTemplateAsync(model, path, person: false);
                    form.Error = null;
                }
                catch (Exception ex) { form.Error = ex.Message; }
                Rebuild();
            });
        }));
        if (templateAnswers.Count > 0)
            section.Children.Add(ViewParts.Button($"Fill in {ViewParts.Count(templateAnswers.Count, "answer")} read from it", () =>
            {
                form.ApplyTemplate(templateAnswers);
                templateAnswers = [];
                Rebuild();
            }));
        if (form.Options.GeneratorUrl.Length > 0)
            section.Children.Add(fields.Link("Create a 5320.23 template", form.Options.GeneratorUrl));
        section.Children.Add(Note("Make it once with serial TEMPLATE and caliber 00."));
        return section;
    }

    private Control IndividualSection()
    {
        const string path = "individual.answers";
        var section = Group("Questions 11.A–11.M.1");
        var warning = ViewParts.Text("This helper only files when every answer is No");
        warning.Foreground = Brushes.IndianRed;
        void Update() => warning.IsVisible = form.EligibilityYes;
        foreach (var question in form.Options.Questions) section.Children.Add(Question(form, path, question, Update));
        Update();
        section.Children.Add(warning);
        section.Children.Add(Field(form, "UPIN (optional)", "individual.upin"));
        return section;
    }

    private Control FirearmSection()
    {
        var count = Note("");
        void UpdateCount()
        {
            var length = new StringInfo(form.Text("firearm.description")).LengthInTextElements;
            count.Text = $"{length} / {form.Options.DescriptionMax} characters";
            count.Foreground = length > form.Options.DescriptionMax ? Brushes.IndianRed : null;
        }
        var description = Input(form.Text("firearm.description"), value =>
        {
            form.SetText("firearm.description", value);
            UpdateCount();
        }, multiline: true);
        UpdateCount();
        return Group("Firearm", Field(form, "Model", "firearm.model"),
            Field(form, "Default overall length (inches)", "firearm.overall_length"),
            Labeled("Description", description), count);
    }

    private Control PeopleSection()
    {
        var section = Group("Other responsible persons");
        for (var i = 1; i < form.People.Count; i++)
        {
            var index = i;
            var person = form.Person(index);
            section.Children.Add(Trailing(ViewParts.Text($"{index + 1}. {person.At("first_name")?.Text} {person.At("last_name")?.Text}"),
                AsyncButton("Edit", () => EditPersonAsync(index)), AsyncButton("Remove", async () =>
                {
                    if (TopLevel.GetTopLevel(this) is Window owner &&
                        await ViewParts.ConfirmAsync(owner, "Remove this responsible person?", "", "Cancel", "Remove"))
                    {
                        form.RemovePerson(index);
                        Rebuild();
                    }
                })));
        }
        section.Children.Add(AsyncButton("Add Responsible Person", () => EditPersonAsync(Math.Max(1, form.People.Count))));
        return section;
    }

    private async Task EditPersonAsync(int index)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var person = form.Person(index);
        var copy = form.Copies.GetValueOrDefault(SettingsForm.CopyKey(index)) ?? "";
        var dialog = new SettingsPersonWindow(model, form.Options, person, copy);
        if (await dialog.ShowDialog<SettingsPersonWindow.Result?>(owner) is not { } result) return;
        form.SetPerson(index, result.Person, result.Copy);
        Rebuild();
    }

    private sealed record CleoPerson(int Person, string Who, bool Set);
    private sealed record CleoPeople(CleoPerson[] People);
    private sealed record CleoSaved(string Warning);

    private async Task ReloadCleoAsync()
    {
        if (form.Exists && form.IsTrust)
        {
            try { cleoPeople = (await model.EngineAsync<CleoPeople>("cleo_copies")).People; }
            catch { cleoPeople = []; }
        }
        else cleoPeople = [];
        UpdateCleoRows();
    }

    private void UpdateCleoRows()
    {
        if (cleoRows is null) return;
        cleoRows.Children.Clear();
        foreach (var person in cleoPeople)
        {
            var state = Note(person.Set ? "Set" : "Not set");
            if (person.Set) state.Foreground = Brushes.SeaGreen;
            var choose = AsyncButton(person.Set ? "Replace…" : "Choose…", async () =>
            {
                const string prompt = "The CLEO copy of the same signed 5320.23 (its footer says \"CLEO Copy\")";
                if (await fields.PickFileAsync(["pdf"], prompt) is { } path)
                    await UpdateCleoAsync(person.Person, path);
            });
            var name = ViewParts.Text(person.Who);
            cleoRows.Children.Add(person.Set
                ? Trailing(name, state, choose, AsyncButton("Remove", () => UpdateCleoAsync(person.Person, null)))
                : Trailing(name, state, choose));
        }
        if (cleoWarning is { Length: > 0 }) cleoRows.Children.Add(Selectable(cleoWarning, Brushes.DarkOrange));
        if (cleoError is not null) cleoRows.Children.Add(Selectable(cleoError, Brushes.IndianRed));
    }

    private Task UpdateCleoAsync(int person, string? path) => WhileBusyAsync(async () =>
    {
        cleoError = cleoWarning = null;
        try
        {
            if (path is null) await model.EngineAsync<JSONValue>("cleo_copy_remove", new { person });
            else cleoWarning = (await model.EngineAsync<CleoSaved>("cleo_copy_set", new { person, path })).Warning;
        }
        catch (Exception ex) { cleoError = ex.Message; }
        await ReloadCleoAsync();
    });
}
