using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using FluentAvalonia.UI.Controls;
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
    private readonly CleoCopyRows cleoCopies;
    private readonly TextBlock edited = Note("Edited");
    private readonly StackPanel status = Stack();
    private readonly ScrollViewer scroll = new();
    private readonly Button save;
    private readonly ProgressBar progress = new() { Width = 36, IsIndeterminate = true };
    private readonly HashSet<string> expandedSections = [];
    private bool disclaimerShown;
    private bool bringAdvancedIntoView;
    private bool busy;
    private bool discardOpen;
    private bool allowClose;
    private bool restoringSection;
    private Dictionary<string, JSONValue> templateAnswers = [];
    private DocumentChip? templateChip;
    private SettingsValidation.Document? selectedTemplateCheck;
    private StackPanel? cleoRows;
    private Section currentSection;

    public SettingsView(MainViewModel model, bool startAdvanced = false)
    {
        this.model = model;
        bringAdvancedIntoView = startAdvanced;
        if (startAdvanced) expandedSections.Add("Advanced");
        currentSection = model.Section;
        fields = new(this, model, message => { form.Error = message; UpdateStatus(); });
        cleoCopies = new(model, form, fields, WhileBusyAsync, UpdateCleoRows);
        form.Edited += UpdateStatus;
        save = AsyncButton("Save", SaveAsync, accent: true);
        var close = AsyncButton("Close", CloseAsync);
        close.IsCancel = true;
        var header = Trailing(ViewParts.Row(ViewParts.Title("Settings"), edited), progress,
            ViewParts.Overflow("More settings actions", ViewParts.MenuItem("Open data folder", model.OpenDataFolder)),
            close, AsyncButton("Revert", RevertAsync), save);
        edited.VerticalAlignment = VerticalAlignment.Center;
        var top = Stack(header, new ScrollViewer { Content = status, MaxHeight = 160 });
        top.Margin = new Thickness(0, 0, 0, 16);
        DockPanel.SetDock(top, Dock.Top);
        Content = new DockPanel { Classes = { "page" }, Children = { top, scroll } };
        UpdateStatus();
    }

    internal void ConfigureHost(Window window)
    {
        window.MinWidth = 620;
        window.MinHeight = 500;
        window.Height = 712;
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
        if (args.PropertyName == nameof(MainViewModel.Notice)) UpdateStatus();
        if (args.PropertyName == nameof(MainViewModel.SetupChecks)) UpdateTemplateStatus();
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

    private async Task CloseAsync() => await CloseSettingsAsync();

    private async Task<bool> CloseSettingsAsync()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || busy || discardOpen) return false;
        if (form.Dirty && !await ConfirmDiscardAsync(owner)) return false;
        allowClose = true;
        owner.Close();
        allowClose = false;
        return true;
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
            selectedTemplateCheck = null;
            cleoCopies.ClearFeedback();
            await ReloadCleoAsync();
        }
        Rebuild();
    });

    private Task SaveAsync() => WhileBusyAsync(async () =>
    {
        await form.SaveAsync(model);
        selectedTemplateCheck = form.Validation.Documents.FirstOrDefault(document => document.Key == "template.0");
        UpdateTemplateStatus();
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
        if (form.Error is { Length: > 0 } error) status.Children.Add(ViewParts.Notice(InfoBarSeverity.Error, error));
        if (!form.Saved) return;
        if (form.Problems.Length > 0)
            status.Children.Add(ViewParts.Notice(InfoBarSeverity.Warning, string.Join("\n", form.Problems),
                "Settings saved. These items still block filing:"));
        else if (model.Notice == "Settings saved")
            status.Children.Add(ViewParts.Notice(InfoBarSeverity.Success, model.Notice));
    }

    private void Rebuild()
    {
        var offset = scroll.Offset;
        cleoRows = null;
        templateChip = null;
        var body = Stack();
        if (!form.Loaded)
        {
            body.Children.Add(ViewParts.Notice(InfoBarSeverity.Error, "Check setup, then choose Revert to try again.",
                "Settings unavailable"));
            var advancedOnly = AdvancedSection();
            body.Children.Add(advancedOnly);
            ShowSections(body, advancedOnly, offset);
            return;
        }
        if (!form.Exists && !disclaimerShown)
        {
            expandedSections.Add("Before you begin");
            disclaimerShown = true;
        }
        if (!form.Exists)
            body.Children.Add(SectionCard("Before you begin", "Read and accept the disclaimer.",
                Symbol.Important, Stack(Selectable(form.Options.Disclaimer),
                    ToggleRow("I understand and accept", form.Accepted, form.Accept))));
        body.Children.Add(SectionCard("Who files", form.IsTrust ? "Trust" : "Individual", Symbol.Contact,
            Applicant(form, "Applicant", () =>
            {
                Rebuild();
                if (form.IsTrust && form.Exists) _ = WhileBusyAsync(ReloadCleoAsync);
            })));
        var you = Stack();
        if (!form.IsTrust) you.Children.Add(Field(form, "Your title", "responsible_persons.0.title"));
        you.Children.Add(fields.Person(() => form.Person(0), person => form.Set("responsible_persons.0", person),
            form.Options, full: false, inline: true));
        if (!form.IsTrust) you.Children.Add(IndividualSection());
        body.Children.Add(SectionCard("You", "Personal details, birthplace and residence", Symbol.Contact, you));
        if (form.IsTrust)
        {
            var trust = Stack(Field(form, "Trust name", "trust.name"),
                Field(form, "Your title", "responsible_persons.0.title"), TemplateSection());
            body.Children.Add(SectionCard("Trust", "Trust name, title and signed template", Symbol.ProtectedDocument, trust));
            body.Children.Add(SectionCard("Other responsible persons",
                ViewParts.Count(Math.Max(0, form.People.Count - 1), "other responsible person"), Symbol.Contact, PeopleSection()));
        }
        var cleo = Stack(Cleo(form));
        if (form.IsTrust && form.Exists)
        {
            cleoRows = Stack();
            cleo.Children.Add(Group("CLEO copies of the 5320.23 (optional)",
                Note("The generator makes a CLEO copy along with the ATF copy. With it, each batch ends with one PDF to mail to your CLEO (no serials on it). Saved right away."),
                cleoRows));
            UpdateCleoRows();
        }
        body.Children.Add(SectionCard("CLEO", "Notification recipient and 5320.23 copies", Symbol.Mail, cleo));
        var files = Stack(fields.File(form, "Fingerprint .eft", "files.eft", "eft"),
            fields.File(form, "Photo", "files.photo", "jpg", "jpeg", "png"));
        if (form.IsTrust)
            files.Children.AddRange([fields.File(form, "Trust document PDF", "files.trust_document", "pdf"),
                Field(form, "Trust document description", "files.trust_document_desc")]);
        files.Children.Add(fields.SupportingDocuments(form));
        body.Children.Add(SectionCard("Documents", "Fingerprints, photo and supporting documents", Symbol.Document, files));
        body.Children.Add(SectionCard("Filing options", "Firearm defaults, control numbers, packets and updates",
            Symbol.List, Stack(FirearmSection(), FilingOptions(form, inline: true))));
        body.Children.Add(SectionCard("Backups", "Optional backup folder on a USB drive or in the cloud",
            Symbol.Folder, fields.BackupFolder(form)));
        var advanced = AdvancedSection();
        body.Children.Add(advanced);
        ShowSections(body, advanced, offset);
    }

    private void ShowSections(Control body, Control advanced, Vector offset)
    {
        scroll.Content = body;
        Dispatcher.UIThread.Post(() =>
        {
            if (bringAdvancedIntoView)
            {
                bringAdvancedIntoView = false;
                advanced.BringIntoView();
            }
            else scroll.Offset = offset;
        }, DispatcherPriority.Loaded);
    }

    private SettingsExpander SectionCard(string title, string summary, Symbol symbol, Control content)
    {
        var card = new SettingsExpander
        {
            Header = ViewParts.BodyStrong(title), Description = summary,
            IconSource = new SymbolIconSource { Symbol = symbol },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsExpanded = expandedSections.Contains(title)
        };
        card.Items.Add(new SettingsExpanderItem
        {
            Content = content, Classes = { "settings-rows" }, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(16)
        });
        card.PropertyChanged += (_, args) =>
        {
            if (args.Property != SettingsExpander.IsExpandedProperty) return;
            if (card.IsExpanded) expandedSections.Add(title);
            else expandedSections.Remove(title);
        };
        return card;
    }

    private Control AdvancedSection()
    {
        var commands = Stack(AsyncButton("Advanced…", async () =>
        {
            if (await CloseSettingsAsync()) model.ShowAdvanced = true;
        }));
        foreach (var (name, title, action) in MainWindow.DebugActions(model))
        {
            var button = AsyncButton(title, async () =>
            {
                if (name is "UseAnotherHelper" or "PreviewRun" or "Classic" && !await CloseSettingsAsync()) return;
                action();
            });
            button.Name = name;
            commands.Children.Add(button);
        }
        return SectionCard("Advanced", "Helper folder, logs and diagnostics", Symbol.Settings, commands);
    }

    private Control TemplateSection()
    {
        var path = form.NewTemplate.Length > 0 ? form.NewTemplate
            : form.TemplateExists && model.Workspace is { } workspace ? Path.Combine(workspace, "forms", "5320.23.pdf") : null;
        var choose = AsyncButton(path is null ? "Choose PDF…" : "Replace…", async () =>
        {
            if (await fields.PickFileAsync(["pdf"]) is not { } path) return;
            await WhileBusyAsync(async () =>
            {
                form.SelectTemplate(0, path);
                selectedTemplateCheck = null;
                templateAnswers = [];
                try
                {
                    templateAnswers = await SettingsForm.ReadTemplateAsync(model, path, person: false);
                    form.Error = null;
                }
                catch (Exception ex) { form.Error = ex.Message; }
                Rebuild();
            });
        });
        AutomationProperties.SetName(choose, "Choose PDF…");
        var make = ViewParts.MenuItem("Make a new 5320.23 template…", async () =>
        {
            if (TopLevel.GetTopLevel(this) is not Window owner) return;
            var sheet = new TemplateBuilderSheet(model, 0, TemplateBuilderSheet.Known(form, 0));
            await sheet.CreateWindow("Make a 5320.23 template").ShowDialog(owner);
            if (sheet.Result is not { } built) return;
            await WhileBusyAsync(async () =>
            {
                form.SelectTemplate(0, built.Atf);
                selectedTemplateCheck = null;
                form.PendingCleo[0] = built.Cleo;
                try
                {
                    form.ApplyTemplate(await SettingsForm.ReadTemplateAsync(model, built.Atf, person: false));
                    form.Error = null;
                }
                catch (Exception ex) { form.Error = ex.Message; }
                templateAnswers = [];
                Rebuild();
            });
        });
        templateChip = new DocumentChip(choose, fields.Reveal, ViewParts.Overflow("More 5320.23 template actions", make));
        fields.SetDocument(templateChip, path ?? "");
        UpdateTemplateStatus();
        var section = Stack(Labeled("Your 5320.23 template", templateChip,
            "Use a signed template with serial TEMPLATE and caliber 00. Save settings to use it.", focus: choose));
        if (templateAnswers.Count > 0)
            section.Children.Add(ViewParts.Button($"Fill in {ViewParts.Count(templateAnswers.Count, "answer")} read from it", () =>
            {
                form.ApplyTemplate(templateAnswers);
                templateAnswers = [];
                Rebuild();
            }));
        return section;
    }

    private void UpdateTemplateStatus()
    {
        if (templateChip is null) return;
        var check = model.SetupChecks.FirstOrDefault(check => check.Label == "Your 5320.23 template");
        var result = selectedTemplateCheck is { } validation ? DocumentChip.Status.FromCheck(validation.Level, validation.Detail) :
            form.NewTemplate.Length > 0 ? new("New template selected · checked when you save") :
            form.TemplateExists && check is not null ? DocumentChip.Status.FromCheck(check.Level, check.Detail) :
            form.TemplateExists ? new("Template exists", true) : new("No template selected", false);
        templateChip.SetStatus(result);
    }

    private Control IndividualSection()
    {
        const string path = "individual.answers";
        var section = Group("Questions 11.A–11.M.1");
        var warning = ViewParts.Notice(InfoBarSeverity.Warning, "This helper only files when every answer is No");
        void Update() => warning.IsOpen = form.EligibilityYes;
        foreach (var question in form.Options.Questions) section.Children.Add(Question(form, path, question, Update, inline: true));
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
            count.Classes.Set("error-text", length > form.Options.DescriptionMax);
        }
        var description = Input(form.Text("firearm.description"), value =>
        {
            form.SetText("firearm.description", value);
            UpdateCount();
        }, multiline: true);
        UpdateCount();
        return Group("Firearm", Field(form, "Model", "firearm.model"),
            Field(form, "Default overall length (inches)", "firearm.overall_length"),
            Labeled("Description", description, "Use the description shown on your form."), count);
    }

    private Control PeopleSection()
    {
        var section = Stack();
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

    private async Task ReloadCleoAsync()
    {
        if (form.Exists && form.IsTrust) await cleoCopies.ReloadAsync();
        UpdateCleoRows();
    }

    private void UpdateCleoRows()
    {
        if (cleoRows is null) return;
        cleoRows.Children.Clear();
        foreach (var person in cleoCopies.People) cleoRows.Children.Add(cleoCopies.Row(person, person.Who));
        cleoCopies.AddFeedback(cleoRows);
    }
}
