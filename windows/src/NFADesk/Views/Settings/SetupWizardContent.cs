using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using NFADesk.Core;
using NFADesk.ViewModels;
using NFADesk.ViewModels.Settings;
using static NFADesk.Views.SettingsFields;

namespace NFADesk.Views;

public sealed partial class SetupWizardView
{
    private void Render()
    {
        var offset = renderedStep == Step ? scroll.Offset : default;
        renderedStep = Step;
        rail.Children.Clear();
        railButtons.Clear();
        string? group = null;
        foreach (var item in SetupSteps.Steps(Individual))
        {
            if (group != item.Group())
            {
                group = item.Group();
                var label = Note(group);
                label.Margin = new Thickness(8, 12, 0, 0);
                rail.Children.Add(label);
            }
            var button = ViewParts.Button(item.Title(), () => Navigate(item));
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Classes.Add("sidebar");
            button.Classes.Set("selected", item == Step);
            railButtons.Add(item, button);
            rail.Children.Add(button);
        }
        heading.Children.Clear();
        heading.Children.AddRange([Note($"STEP {(int)Step} OF 12"), ViewParts.Title(Step switch
        {
            SetupStep.WhoFiles => "Who is filing?",
            SetupStep.You => "What are your details?",
            SetupStep.OtherPeople => "Who else is a responsible person?",
            SetupStep.Documents => "Which documents will you use?",
            SetupStep.Eligibility => "How do you answer these questions?",
            SetupStep.Cleo => "Who will receive the CLEO copy?",
            SetupStep.Options => "Which options do you want?",
            SetupStep.Check => "Check your answers",
            _ => Step.Title()
        }), Note(Subtitle()), error]);

        var previous = Step.Previous(Individual);
        footer.Children.Clear();
        back = previous is { } destination ? ViewParts.Button("Back", () => Navigate(destination)) : null;
        advance = AsyncButton(Step == SetupStep.Practice ? "Go to your inventory" : "Continue", AdvanceAsync,
            accent: Step is not (SetupStep.Install or SetupStep.Practice));
        advance.IsDefault = true;
        footer.Children.Add(new Separator());
        workingIndicator = new ProgressBar { Width = 36, IsIndeterminate = true };
        footer.Children.Add(Trailing((Control?)back ?? new Panel(), workingIndicator, advance));

        documentStatus.Clear();
        documentCleoRow = null;
        defaults = null;
        updateEligibility = null;
        if (Step >= SetupStep.Disclaimer && !form.Loaded)
            scroll.Content = working ? Note("Reading helper settings…") : AsyncButton("Read settings again", PrepareFormAsync);
        else
            scroll.Content = Stack(NewStepError(), StepContent());
        scroll.Offset = offset;
        UpdateStatus();
    }

    private bool CanAdvance() => Current && !Locked && (Step < SetupStep.Disclaimer || form.Loaded)
        && (Step != SetupStep.Helper || workspace is not null)
        && (Step != SetupStep.Install || model.Ready && (InstallExit is null or 0))
        && (Step != SetupStep.Practice || Draft.Done.Contains(SetupStep.Check));

    private void UpdateProgress()
    {
        foreach (var (step, button) in railButtons)
        {
            button.Content = $"{(Draft.Done.Contains(step) ? "✓" : ((int)step).ToString())}    {step.Title()}";
            button.IsEnabled = !Locked && CanVisit(step);
        }
        railProgress.Value = Draft.CompletedCount;
        complete.Text = $"{Draft.CompletedCount} of 12 complete";
    }

    private void UpdateStatus()
    {
        if (!attached) return;
        ViewParts.ShowNotice(notice, model.Notice);
        later.IsEnabled = !Locked;
        if (workingIndicator is not null) workingIndicator.IsVisible = Locked;
        scroll.IsEnabled = !working && (model.CanSetUp || Step == SetupStep.Install);
        if (scroll.Content is SelectableTextBlock or TextBlock)
            scroll.IsEnabled = true;
        if (advance is not null) advance.IsEnabled = CanAdvance();
        if (back is not null) back.IsEnabled = !Locked;
        ViewParts.ShowNotice(error, model.SetupDraftError ?? (showStepErrors ? null : form.Error) ??
            (showStepErrors && Step is SetupStep.Check or SetupStep.Disclaimer ? null : localError) ?? model.Error);
        if (defaults is not null) defaults.IsVisible = form.Validation.Errors.Any(problem => Target(problem) == SetupStep.Options);
        foreach (var (key, chip) in documentStatus)
        {
            var result = form.Validation.Documents.FirstOrDefault(document => document.Key == key);
            chip.SetStatus(result is null ? new("Choose a file to check it") : DocumentChip.Status.FromCheck(result.Level, result.Detail));
        }
        updateEligibility?.Invoke();
        UpdateStepErrors();
        UpdateProgress();
        if (Step == SetupStep.Install) UpdateInstaller();
    }

    private string Subtitle() => Step switch
    {
        SetupStep.Helper => model.ManagedFolder is null ? "Connect the folder that fills your forms in eForms." : "NFA Desk includes the eforms-form1 helper.",
        SetupStep.Install => "A private Python environment and browser for your helper.",
        SetupStep.Disclaimer => "Please read this before preparing an application.",
        SetupStep.WhoFiles => "File for your trust or in your own name.",
        SetupStep.You => "Your details, just as they appear on your documents.",
        SetupStep.OtherPeople => "Include every other responsible person in your trust.",
        SetupStep.Documents => "Choose the files once. The helper checks them locally.",
        SetupStep.Eligibility when form.IsTrust && form.People.Count > 1 =>
            $"Person {PersonIndex + 1} of {form.People.Count} · {PersonName(PersonIndex)}. Review the questions for each person.",
        SetupStep.Eligibility => "Read every question and choose Yes or No.",
        SetupStep.Cleo => "Review your notification recipient. Nothing is sent here.",
        SetupStep.Options => "Choose your backup and update preferences.",
        SetupStep.Check => "Review what you entered, then check that setup is ready.",
        _ => "See how the filing flow works. Practice never submits."
    };

    private Control StepContent() => Step switch
    {
        SetupStep.Helper => Helper(),
        SetupStep.Install => Install(),
        SetupStep.Disclaimer => Disclaimer(),
        SetupStep.WhoFiles => WhoFiles(),
        SetupStep.You => You(),
        SetupStep.OtherPeople => OtherPeople(),
        SetupStep.Documents => Documents(),
        SetupStep.Eligibility => Eligibility(),
        SetupStep.Cleo => Stack(
            Note(cleoRead ? "Read from your 5320.23 · edit if needed" :
                "No CLEO details were read from your template. Type the recipient below."),
            SettingsFields.Cleo(form), Note("Preparing a CLEO copy does not send it. You arrange delivery yourself.")),
        SetupStep.Options => Options(),
        SetupStep.Check => Check(),
        _ => Practice()
    };

    private Control Helper()
    {
        var panel = Stack();
        if (model.ManagedFolder is null)
            panel.Children.Add(Group("Get the eforms-form1 folder",
                Note("Download the helper, extract the folder, then choose it here. Already have it? Choose its current location."),
                ViewParts.Row(fields.Link("Download eforms-form1", MainViewModel.HelperDownloadUrl.AbsoluteUri),
                    new Button { Content = "Choose eforms-form1 folder…", Command = model.ChooseWorkspaceCommand }),
                Note("NFA Desk needs the helper’s preset support. For now, use the presets branch of ecrawshaw/eforms-form1.")));
        if (workspace is not null)
        {
            var folder = ViewParts.Notice(InfoBarSeverity.Success, Path.GetFileName(workspace));
            ToolTip.SetTip(folder, workspace);
            panel.Children.Add(folder);
        }
        if (model.ManagedFolder is not null)
        {
            var row = ViewParts.Row(new Button { Content = "Use my existing eforms-form1 folder…", Command = model.ChooseWorkspaceCommand });
            if (model.UsingOtherHelper) row.Children.Add(new Button { Content = "Use built-in helper", Command = model.UseBuiltInHelperCommand });
            row.IsEnabled = model.CanSetUp;
            panel.Children.Add(row);
        }
        panel.Children.Add(Note(Privacy));
        return panel;
    }

    private Control Disclaimer()
    {
        var accept = Toggle("I understand and accept", form.Accepted, form.Accept);
        accept.IsEnabled = !form.Exists;
        var panel = Group("Please read and understand", Selectable(form.Options.Disclaimer),
            new ErrorField("disclaimer", accept) { Children = { accept } });
        if (form.Exists) panel.Children.Add(Note("Already accepted for this workspace"));
        return Stack(panel, Note(Privacy));
    }

    private Control WhoFiles()
    {
        var panel = Stack(Group("Applicant", Applicant(form, "Who files", Render)));
        if (form.IsTrust)
            panel.Children.Add(Group("Your trust", TemplateButton(),
                Field(form, "Trust name", "trust.name"),
                fields.File(form, "Trust document PDF", "files.trust_document", "pdf"),
                Field(form, "Trust document description", "files.trust_document_desc")));
        else panel.Children.Add(Note("Your name and contact details also come from your eForms account when you sign in."));
        return panel;
    }

    private Control You() => Stack(TemplateButton(), Person(0, sections: true),
        Field(form, "UPIN (optional)", "individual.upin"),
        Note("Review details read from your 5320.23 and fill in anything missing."));

    private async Task BuildTemplateAsync(int index)
    {
        if (Locked || TopLevel.GetTopLevel(this) is not Window owner) return;
        var sheet = new TemplateBuilderSheet(model, index, TemplateBuilderSheet.Known(form, index));
        await sheet.CreateWindow("Make a 5320.23 template").ShowDialog(owner);
        if (sheet.Result is not { } built || !Current) return;
        form.PendingCleo[index] = built.Cleo;
        await ReadTemplateAsync(built.Atf, index);
    }

    private Control TemplateButton() => TemplateChip(0, out _, shortcut: true);

    private async Task ChooseTemplateAsync(int index)
    {
        if (!Locked && await fields.PickFileAsync(["pdf"]) is { } path) await ReadTemplateAsync(path, index);
    }

    private Control Person(int index, bool sections = false)
    {
        var prefix = $"responsible_persons.{index}";
        return fields.Person(() => form.Person(index), person => form.Set(prefix, person),
            form.Options, full: true, prefix, sections);
    }

    private string PersonName(int index)
    {
        if (index == 0) return "You";
        var name = $"{form.Text($"responsible_persons.{index}.first_name")} {form.Text($"responsible_persons.{index}.last_name")}".Trim();
        return name.Length == 0 ? $"Responsible person {index + 1}" : name;
    }

    private Control OtherPeople()
    {
        var panel = Stack(Note("Your details are in You. Each other person needs their own signed 5320.23, photo and fingerprint file."));
        for (var i = 1; i < form.People.Count; i++)
        {
            var index = i;
            panel.Children.Add(new Expander
            {
                Header = PersonName(index), HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = Stack(Person(index), ViewParts.Button("Remove person", () =>
                {
                    form.RemovePerson(index);
                    Render();
                }))
            });
        }
        panel.Children.Add(ViewParts.Button("Add responsible person", () =>
        {
            form.AddPerson();
            Render();
        }));
        return panel;
    }

    private Control PersonPicker()
    {
        var choices = Enumerable.Range(0, Individual ? 1 : Math.Max(1, form.People.Count)).Select(PersonName).ToArray();
        var people = new ComboBox { ItemsSource = choices, SelectedIndex = PersonIndex };
        people.SelectionChanged += (_, _) =>
        {
            if (people.SelectedIndex < 0 || people.SelectedIndex == selectedPerson) return;
            selectedPerson = people.SelectedIndex;
            Render();
        };
        return Labeled("Person", people, "Choose whose answers to review, e.g. You.");
    }

    private string? TemplatePath(int index)
    {
        if (index == 0)
            return form.NewTemplate.Length > 0 ? form.NewTemplate :
                form.TemplateExists && workspace is not null ? Path.Combine(workspace, "forms", "5320.23.pdf") : null;
        if (form.Copies.TryGetValue(SettingsForm.CopyKey(index), out var path)) return path;
        var name = form.Text($"responsible_persons.{index}.template");
        return name.Length == 0 || workspace is null ? null : Path.Combine(workspace, "forms", name);
    }

    private Control TemplateRow(int index)
    {
        var title = index == 0 && Individual ? "5320.23 template (optional)" : "Signed 5320.23 template";
        var chip = TemplateChip(index, out var choose);
        return Labeled(title, chip, "PDF, e.g. signed-5320-23.pdf", $"template.{index}", choose);
    }

    private DocumentChip TemplateChip(int index, out Button choose, bool shortcut = false)
    {
        var path = TemplatePath(index);
        const string fill = "Fill from your 5320.23…";
        choose = AsyncButton(shortcut ? fill : path is null ? "Choose PDF…" : "Replace…", () => ChooseTemplateAsync(index));
        AutomationProperties.SetName(choose, shortcut ? fill : "Choose signed 5320.23 template");
        Button? more = null;
        if (!shortcut)
        {
            var read = ViewParts.MenuItem("Read again", async () =>
            {
                if (path is not null) await ReadTemplateAsync(path, index, replacing: false);
            });
            read.IsEnabled = path is not null;
            more = ViewParts.Overflow("More 5320.23 template actions", read);
        }
        var chip = new DocumentChip(choose, fields.Reveal, more);
        fields.SetDocument(chip, path ?? "");
        if (form.IsTrust) documentStatus[$"template.{index}"] = chip;
        return chip;
    }

    private Control DocumentRow(string title, string key, params string[] extensions) =>
        fields.File(title, () => form.Text(key), value => form.SetText(key, value), extensions,
            track: chip => documentStatus[key] = chip, key: key);

    private Control Documents()
    {
        var index = PersonIndex;
        var panel = Stack();
        if (form.IsTrust || form.NewTemplate.Length > 0) panel.Children.Add(PersonPicker());
        panel.Children.Add(Note("Each person needs one signed 5320.23 template (serial TEMPLATE, caliber 00). Make it here, or choose one you already have. Each person uses the CLEO where they live."));
        panel.Children.Add(AsyncButton($"Make a 5320.23 template for {PersonName(index)}…", () => BuildTemplateAsync(index)));
        var person = Group(PersonName(index));
        if (form.IsTrust || index == 0)
        {
            documentCleoRow = Stack();
            person.Children.AddRange([TemplateRow(index), documentCleoRow]);
            UpdateDocumentCleoRow();
        }
        var prefix = index == 0 ? "files" : $"responsible_persons.{index}";
        person.Children.Add(Group("Photo and fingerprints", DocumentRow("Passport-style photo", $"{prefix}.photo", "jpg", "jpeg", "png"),
            DocumentRow("Fingerprint card (.eft)", $"{prefix}.eft", "eft")));
        panel.Children.Add(person);
        if (form.IsTrust) panel.Children.Add(DocumentRow("Trust document PDF", "files.trust_document", "pdf"));
        panel.Children.Add(Group("Supporting documents · optional", fields.SupportingDocuments(form)));
        if (templateNote is not null) panel.Children.Add(Note(templateNote));
        return panel;
    }

    private void UpdateDocumentCleoRow()
    {
        if (!Current || documentCleoRow is not { } panel) return;
        panel.Children.Clear();
        var index = PersonIndex;
        var person = cleoCopies.People.FirstOrDefault(copy => copy.Person == index + 1);
        const string title = "5320.23 CLEO copy · optional";
        if (form.IsTrust || person is not null)
        {
            var note = CleoCopyRows.SetupNote(form.Exists, form.HasSavedAtfTemplate(index, workspace));
            if (note is not null)
            {
                panel.Children.AddRange([ViewParts.Text(title), Note(note)]);
                return;
            }
            if (person is not null) panel.Children.Add(cleoCopies.Row(person, title));
            else
            {
                panel.Children.Add(ViewParts.Text(title));
                if (cleoCopies.Loading) panel.Children.Add(Note("Reading CLEO copies…"));
                else if (cleoCopies.LoadError is null) panel.Children.Add(Note("Continue setup to save this person before adding a CLEO copy."));
            }
        }
        cleoCopies.AddFeedback(panel, index + 1);
    }

    private int? NextUnansweredPerson()
    {
        if (Step != SetupStep.Eligibility || !form.IsTrust || form.People.Count < 2 || form.EligibilityYes) return null;
        bool NeedsAnswers(int index) => form.Options.Questions.Any(question =>
            form.Answer($"responsible_persons.{index}.answers", question.Id).Length == 0);
        if (NeedsAnswers(PersonIndex)) return null;
        for (var offset = 1; offset < form.People.Count; offset++)
        {
            var index = (PersonIndex + offset) % form.People.Count;
            if (NeedsAnswers(index)) return index;
        }
        return null;
    }

    private Control Eligibility()
    {
        var panel = Stack();
        if (form.IsTrust)
            panel.Children.AddRange([PersonPicker(), Note("Review these alongside each person’s signed 5320.23. Their template remains the filing document.")]);
        var questions = Group("Questions 11.A–11.M.1");
        var warning = ViewParts.Notice(InfoBarSeverity.Informational);
        updateEligibility = () =>
        {
            var next = NextUnansweredPerson();
            if (advance != null) advance.Content = next is int person ? $"Next person: {PersonName(person)}" : "Continue";
            warning.Severity = form.EligibilityYes ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
            ViewParts.ShowNotice(warning, form.EligibilityYes
                ? "Stop here. This helper only files when every answer is No. Review the full question in eForms."
                : next is int index ? $"Review the eligibility questions for {PersonName(index)} next."
                : form.EligibilityComplete ? "Eligibility review complete." : "Answer each question for the selected person.");
        };
        var path = form.IsTrust ? $"responsible_persons.{PersonIndex}.answers" : "individual.answers";
        foreach (var question in form.Options.Questions) questions.Children.Add(Question(form, path, question, updateEligibility));
        panel.Children.AddRange([questions, warning]);
        return panel;
    }

    private Control Options()
    {
        var restore = ViewParts.Button("Restore helper defaults", form.RestoreFirearmDefaults);
        defaults = Group("Defaults need attention",
            Note("Restore the helper’s defaults to continue. You can edit the model, description and overall length in Settings after setup."),
            new ErrorField("defaults", restore) { Children = { restore } });
        return Stack(Group("Storage & updates", fields.Options(form)), defaults);
    }

    private Control Check()
    {
        var again = AsyncButton("Check again", CheckSetupAsync);
        var panel = Stack(AnswerCards(), new ErrorField("checks", again)
        {
            Children = { Trailing(ViewParts.Subtitle("Setup checks"), again) }
        });
        if (!form.Exists || form.Validation.Errors.Length > 0) panel.Children.Add(Note("Review the items below"));
        foreach (var problem in form.Validation.Errors) panel.Children.Add(CheckRow(problem, "", false, Target(problem)));
        if (!form.EligibilityComplete)
            panel.Children.Add(CheckRow("Eligibility", form.EligibilityYes ? "An answer is Yes. Stop here." :
                "Answer every question for each person.", false, SetupStep.Eligibility));
        foreach (var check in model.SetupChecks)
            if (check.Label != "Settings" || form.Exists)
                panel.Children.Add(CheckRow(check.Label, check.Detail, check.Level == "ok", Target(check.Label + " " + check.Detail)));
        foreach (var problem in form.Problems) panel.Children.Add(CheckRow(problem, "", false, Target(problem)));
        return panel;
    }

    private Control CheckRow(string label, string detail, bool okay, SetupStep destination)
    {
        var action = okay ? null : ViewParts.Button("Fix", () => Navigate(destination));
        return ViewParts.Notice(okay ? InfoBarSeverity.Success : InfoBarSeverity.Warning,
            detail.Length == 0 ? null : SafeAnswer(detail), SafeAnswer(label), action);
    }

    private Control Practice()
    {
        var skipped = Note("Practice skipped. You can try it later from your inventory.");
        skipped.IsVisible = skippedPractice;
        var practice = AsyncButton("Add a test item TEST-001 and practice", PracticeAsync, accent: true);
        practice.IsEnabled = form.Exists && form.EligibilityComplete && Draft.Done.Contains(SetupStep.Check);
        var skip = ViewParts.Button("Skip", () =>
        {
            skippedPractice = true;
            Draft.Done.Add(SetupStep.Practice);
            Stash();
            skipped.IsVisible = true;
        });
        return Stack(Group("Meet your filing flow.",
            Note("Add one queued item with serial TEST-001, then open a practice run. The helper fills eForms and stops before signing and submission."),
            Labeled("Serial", ViewParts.Text("TEST-001")), Labeled("Submission", ViewParts.Text("Disabled for practice")),
            Note("You can remove the test item from your inventory afterwards."),
            ViewParts.Row(practice, skip), skipped), Note(Privacy));
    }

    private TextBlock? installTitle;
    private InfoBar? installError;
    private ProgressBar? installProgress;
    private TextBox? installLog;
    private Button? installStart;
    private Button? installStop;
    private readonly Dictionary<InstallPhase, TextBlock> installPhases = [];

    private Control Install()
    {
        installTitle = ViewParts.Text("", 16, true);
        installError = ViewParts.Notice(InfoBarSeverity.Error);
        installProgress = new ProgressBar { Maximum = 4 };
        installStart = AsyncButton("Install dependencies", model.InstallForSetupAsync, accent: true);
        installStop = ViewParts.Button("Stop installation", model.Interrupt);
        installLog = new TextBox { IsReadOnly = true, Height = 210, FontFamily = FontFamily.Parse("monospace"), FontSize = 12 };
        var details = new Expander { Header = "Show details", Content = installLog, IsExpanded = showInstallDetails };
        details.Expanded += (_, _) => showInstallDetails = true;
        details.Collapsed += (_, _) => showInstallDetails = false;
        var panel = Stack(installTitle, installProgress);
        installPhases.Clear();
        foreach (var phase in new[] { InstallPhase.Python, InstallPhase.Dependencies, InstallPhase.Browser })
        {
            var label = Note(phase.Title());
            installPhases[phase] = label;
            panel.Children.Add(label);
        }
        panel.Children.AddRange([installError, installStart, installStop, details,
            Note("Everything is installed for this helper folder. This can take a few minutes.")]);
        UpdateInstaller();
        UpdateInstallerLog();
        return panel;
    }

    private void UpdateInstaller()
    {
        if (installTitle is null) return;
        var installer = model.SetupInstaller;
        var phase = installer.Workspace == workspace ? installer.Phase : InstallPhase.Starting;
        var exit = InstallExit;
        var running = installer.Running && installer.Workspace == workspace;
        installTitle.Text = running ? phase.Title() : exit == 0 ? "Your helper is ready" :
            exit is not null ? "Installation needs attention" : model.Ready ? "Dependencies are installed" : "Install dependencies";
        installProgress!.IsVisible = running;
        installProgress.Value = (double)phase;
        foreach (var (item, label) in installPhases)
        {
            var done = exit == 0 || phase > item;
            label.Text = $"{(done ? "✓" : "○")}  {item.Title()}";
            label.Classes.Set("success-text", done);
        }
        ViewParts.ShowNotice(installError!, exit is not null and not 0
            ? $"The installer ended with exit code {exit}. Review the details, then retry." : null);
        installStart!.IsVisible = !running;
        installStart.IsEnabled = !Locked && workspace is not null;
        installStart.Content = exit is not null and not 0 ? "Retry" : model.Ready ? "Repair installation" : "Install dependencies";
        installStop!.IsVisible = running;
        installStop.IsEnabled = !installer.StopRequested;
    }

    private void UpdateInstallerLog()
    {
        if (installLog is null) return;
        installLog.Text = model.SetupInstaller.Workspace == workspace && model.SetupInstaller.Log.Length > 0
            ? model.SetupInstaller.Log : "Installer output appears here.";
    }
}
