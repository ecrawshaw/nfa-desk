using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using FluentAvalonia.UI.Controls;
using NFADesk.Core;
using NFADesk.ViewModels;
using NFADesk.ViewModels.Settings;
using static NFADesk.Views.SettingsFields;

namespace NFADesk.Views;

public sealed partial class SetupWizardView : UserControl
{
    private const string Privacy = "Your login, emailed code, signing PIN and SSN stay in your browser. NFA Desk never asks for or stores them.";
    private readonly MainViewModel model;
    private readonly string? workspace;
    private readonly SettingsForm form = new();
    private readonly SettingsFields fields;
    private readonly CleoCopyRows cleoCopies;
    private readonly Dictionary<string, DocumentChip> documentStatus = [];
    private readonly ScrollViewer scroll = new() { Padding = new Thickness(0, 0, 16, 0) };
    private readonly StackPanel rail = Stack();
    private readonly StackPanel footer = Stack();
    private readonly StackPanel heading = Stack();
    private readonly InfoBar error = ViewParts.Notice(InfoBarSeverity.Error);
    private readonly InfoBar notice = ViewParts.Notice(InfoBarSeverity.Success);
    private SetupStep? checkEditStep;
    private bool showStepErrors;
    private readonly Button later;
    private CancellationTokenSource? pendingValidation;
    private SetupStep? renderedStep;
    private Action? updateEligibility;
    private Control? defaults;
    private StackPanel? documentCleoRow;
    private int selectedPerson;
    private bool attached;
    private bool working;
    private bool cleoRead;
    private bool lastCheckPassed;
    private bool skippedPractice;
    private bool showInstallDetails;
    private string? templateNote;
    private string? localError;

    private SetupDraft Draft => model.SetupDraft;
    private SetupStep Step => Draft.ResumeStep;
    private bool Individual => form.Loaded && !form.IsTrust;
    private bool Locked => working || !model.CanSetUp;
    private bool Current => attached && model.Workspace == workspace && model.ShowSetupWizard;
    private int PersonIndex => Math.Min(selectedPerson, Math.Max(0, form.People.Count - 1));
    private int? InstallExit => model.SetupInstaller.Workspace == workspace ? model.SetupInstaller.ExitCode : null;
    internal bool Working => working;
    private readonly Dictionary<SetupStep, Button> railButtons = [];
    private readonly ProgressBar railProgress = new() { Maximum = 12 };
    private readonly TextBlock complete = Note("");
    private ProgressBar? workingIndicator;
    private Button? advance;
    private Button? back;

    public SetupWizardView(MainViewModel model)
    {
        this.model = model;
        workspace = model.Workspace;
        fields = new(this, model, message => { localError = message; UpdateStatus(); });
        cleoCopies = new(model, form, fields, EditCleoCopyAsync, UpdateDocumentCleoRow);
        later = ViewParts.Button("Finish later", model.DeferSetup);

        var header = Trailing(ViewParts.Row(ViewParts.Text("NFA Desk", 16, true), Note("Set up your workspace")),
            Note("Progress saves as you go"), later);
        header.Margin = new Thickness(26, 16);
        DockPanel.SetDock(header, Dock.Top);

        var progress = Stack(railProgress, complete, Note($"Stored on {MainWindow.ThisComputer}"));
        progress.Margin = new Thickness(12);
        DockPanel.SetDock(progress, Dock.Bottom);
        var sidebar = new DockPanel { Margin = new Thickness(10), Children = { progress, new ScrollViewer { Content = rail } } };

        heading.Margin = new Thickness(0, 0, 0, 12);
        DockPanel.SetDock(heading, Dock.Top);
        notice.Margin = new Thickness(0, 0, 0, 12);
        DockPanel.SetDock(notice, Dock.Top);
        footer.Margin = new Thickness(0, 12, 0, 0);
        DockPanel.SetDock(footer, Dock.Bottom);
        var card = ViewParts.Card(scroll);
        card.VerticalAlignment = VerticalAlignment.Top;
        var content = new DockPanel
        {
            Classes = { "page" }, Margin = new Thickness(24, 16, 24, 24), Children = { heading, notice, footer, card }
        };
        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("228,*") };
        layout.Children.Add(ViewParts.Card(sidebar, 0));
        Grid.SetColumn(content, 1);
        layout.Children.Add(content);
        Content = new DockPanel { Children = { header, layout } };

        form.Edited += OnEdited;
        AttachedToVisualTree += (_, _) =>
        {
            attached = true;
            model.PropertyChanged += OnModelChanged;
            model.SetupInstaller.PropertyChanged += OnInstallerChanged;
            Dispatcher.UIThread.Post(() => _ = InitializeAsync());
        };
        DetachedFromVisualTree += (_, _) =>
        {
            attached = false;
            CancelValidation();
            model.PropertyChanged -= OnModelChanged;
            model.SetupInstaller.PropertyChanged -= OnInstallerChanged;
        };
    }

    private async Task InitializeAsync()
    {
        if (!Current) return;
        Render();
        if (model.Ready) await PrepareFormAsync();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!Current) return;
        switch (args.PropertyName)
        {
            case nameof(MainViewModel.Ready):
                if (model.Ready && !form.Loaded && !working) _ = PrepareFormAsync();
                UpdateStatus();
                break;
            case nameof(MainViewModel.CanSetUp):
            case nameof(MainViewModel.SetupDraftError):
            case nameof(MainViewModel.Error):
            case nameof(MainViewModel.Notice):
                UpdateStatus();
                break;
            case nameof(MainViewModel.SetupBanner):
                if (renderedStep is not null && renderedStep != Step) ShowStep();
                else UpdateProgress();
                break;
        }
    }

    private void OnInstallerChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!Current || Step != SetupStep.Install) return;
        if (args.PropertyName == nameof(SetupInstaller.Log)) UpdateInstallerLog();
        else if (args.PropertyName is nameof(SetupInstaller.Phase) or nameof(SetupInstaller.Running)
                 or nameof(SetupInstaller.ExitCode) or nameof(SetupInstaller.StopRequested))
            UpdateInstaller();
    }

    private void ShowStep()
    {
        selectedPerson = 0;
        showStepErrors = false;
        localError = form.Error = null;
        Render();
        if (Step == SetupStep.Check) _ = CheckSetupAsync();
        if (Step == SetupStep.Documents) _ = ReloadDocumentCleoAsync();
    }

    private bool CanVisit(SetupStep destination) => destination switch
    {
        SetupStep.Helper => true,
        SetupStep.Install => workspace is not null,
        _ => workspace is not null && model.Ready && form.Loaded &&
            (destination <= SetupStep.Disclaimer || form.Exists || form.Accepted) &&
            (destination != SetupStep.Practice || Draft.Done.Contains(SetupStep.Check))
    };

    private void Navigate(SetupStep destination, bool changeAnswer = false)
    {
        if (Locked || !CanVisit(destination) || destination == Step) return;
        checkEditStep = changeAnswer ? destination : null;
        Draft.Step = destination;
        Stash();
        if (renderedStep != Step) ShowStep();
    }

    private bool Stash()
    {
        if (!Current) return false;
        if (form.Loaded)
        {
            form.Stash(Draft);
            Draft.CleoRead = cleoRead;
        }
        return model.PersistSetupDraft();
    }

    private async Task PrepareFormAsync()
    {
        if (working || form.Loaded || !Current) return;
        working = true;
        Render();
        try
        {
            await form.LoadAsync(model);
            if (!Current || !form.Loaded) return;
            form.Restore(Draft);
            cleoRead = Draft.CleoRead;
            if (Draft.Settings is null)
            {
                for (var i = 0; i < (Individual ? 1 : form.People.Count); i++)
                    if (TemplatePath(i) is { } path && Current)
                        await ApplyTemplateAsync(path, i, replacing: false);
            }
            Stash();
            await form.ValidateAsync(model);
        }
        finally
        {
            working = false;
            if (Current) Render();
        }
        if (Current && Step == SetupStep.Check) await CheckSetupAsync();
        if (Current && Step == SetupStep.Documents && form.Loaded) await ReloadDocumentCleoAsync();
    }

    private async Task ReloadDocumentCleoAsync()
    {
        var reload = cleoCopies.ReloadAsync();
        UpdateDocumentCleoRow();
        await reload;
        UpdateDocumentCleoRow();
    }

    private async Task EditCleoCopyAsync(Func<Task> edit)
    {
        if (!Current || Locked || Step != SetupStep.Documents) return;
        working = true;
        UpdateStatus();
        try { await edit(); }
        finally { working = false; UpdateStatus(); }
    }

    private void OnEdited()
    {
        if (!Current) return;
        Draft.Done.Remove(Step);
        Draft.Done.Remove(SetupStep.Check);
        Draft.Done.Remove(SetupStep.Practice);
        Draft.Finished = false;
        lastCheckPassed = false;
        Stash();
        UpdateStatus();
        CancelValidation();
        if (!working && model.CanSetUp)
        {
            pendingValidation = new CancellationTokenSource();
            _ = ValidateAfterEditAsync(pendingValidation.Token);
        }
    }

    private void CancelValidation()
    {
        pendingValidation?.Cancel();
        pendingValidation?.Dispose();
        pendingValidation = null;
    }

    private async Task ValidateAfterEditAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(300, token);
            if (!Current || Locked) return;
            await form.ValidateAsync(model, token);
            if (Current && !token.IsCancellationRequested) UpdateStatus();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private SetupStep Target(string message)
    {
        var target = SetupSteps.Fixing(message);
        return Individual && target == SetupStep.OtherPeople ? SetupStep.You : target;
    }

    private async Task ReadTemplateAsync(string path, int index, bool replacing = true)
    {
        if (Locked || !Current) return;
        CancelValidation();
        working = true;
        UpdateStatus();
        try
        {
            var read = await ApplyTemplateAsync(path, index, replacing);
            if (!Current) return;
            Stash();
            if (read) await form.ValidateAsync(model);
        }
        finally
        {
            working = false;
            if (Current) Render();
        }
    }

    private async Task<bool> ApplyTemplateAsync(string path, int index, bool replacing)
    {
        if (replacing) form.SelectTemplate(index, path);
        try
        {
            var values = await SettingsForm.ReadTemplateAsync(model, path, person: index != 0);
            if (!Current) return false;
            if (index == 0 && values.Keys.Any(key => key.StartsWith("cleo.", StringComparison.Ordinal))) cleoRead = true;
            form.ApplyTemplate(values, index, replacing);
            templateNote = values.Count == 0
                ? "No answers could be read from this PDF. Type your details and CLEO recipient in their steps."
                : $"Read {ViewParts.Count(values.Count, "answer")} from the 5320.23 · review and edit if needed.";
            form.Error = null;
            return true;
        }
        catch (Exception ex)
        {
            form.Error = ex.Message;
            return false;
        }
    }

    private async Task CheckSetupAsync()
    {
        if (!Current || Locked || !form.Loaded) return;
        CancelValidation();
        working = true;
        lastCheckPassed = false;
        localError = null;
        UpdateStatus();
        try
        {
            if (await form.ValidateAsync(model) && (form.Exists || form.Accepted)) await form.SaveAsync(model);
            lastCheckPassed = await model.RefreshSetupChecksAsync(force: true);
            Stash();
        }
        finally
        {
            working = false;
            if (Current) Render();
        }
    }

    private async Task AdvanceAsync()
    {
        if (!CanAdvance()) return;
        if (NextUnansweredPerson() is int nextPerson)
        {
            selectedPerson = nextPerson;
            localError = null;
            scroll.Offset = default;
            Render();
            return;
        }
        var step = Step;
        localError = null;
        CancelValidation();
        if (step == SetupStep.Disclaimer && !form.Exists && !form.Accepted)
        {
            localError = "Accept the disclaimer to continue.";
            ShowContinueErrors();
            return;
        }

        if (step is >= SetupStep.WhoFiles and <= SetupStep.Options && !await ValidateStepAsync(step))
        {
            ShowContinueErrors();
            return;
        }
        if (step == SetupStep.Check)
        {
            await CheckSetupAsync();
            if (!lastCheckPassed || !form.Exists || !form.Saved || form.Validation.Errors.Length != 0 ||
                !form.EligibilityComplete || model.SetupChecks.Count == 0 ||
                model.SetupChecks.Any(check => check.Level == "fail") || form.Problems.Length != 0)
            {
                localError = "Fix the items that block filing before continuing.";
                ShowContinueErrors();
                return;
            }
        }
        if (!Current) return;
        Draft.Done.Add(step);
        if (step == SetupStep.Practice)
        {
            Draft.Done.UnionWith(SetupSteps.Steps(Individual));
            Draft.Finished = true;
            if (Stash())
            {
                model.ShowSetupWizard = false;
                model.Section = Section.Inventory;
            }
        }
        else if ((checkEditStep == step ? SetupStep.Check : step.Next(Individual)) is { } next)
        {
            checkEditStep = null;
            Draft.Step = next;
            Stash();
            if (renderedStep != Step) ShowStep();
        }
    }

    private async Task<bool> ValidateStepAsync(SetupStep step)
    {
        working = true;
        UpdateStatus();
        try
        {
            var valid = await form.ValidateAsync(model);
            if (!Current || form.Error is not null || form.Validation.Errors.Any(message => Target(message) == step)) return false;
            if (step == SetupStep.Documents && form.Validation.Documents.Any(document => document.Level is not ("ok" or "warn")))
                return false;
            if (step == SetupStep.Eligibility && !form.EligibilityComplete) return false;
            if (!valid || !form.Exists && !form.Accepted) return true;
            await form.SaveAsync(model);
            Stash();
            return form.Saved;
        }
        finally
        {
            working = false;
            if (Current) UpdateStatus();
        }
    }

    private async Task PracticeAsync()
    {
        if (Locked || !form.Exists || !form.EligibilityComplete || !Draft.Done.Contains(SetupStep.Check)) return;
        working = true;
        localError = null;
        UpdateStatus();
        try
        {
            const string serial = "TEST-001";
            await model.RefreshInventoryAsync();
            if (!Current) return;
            var existing = model.Snapshot.Items.FirstOrDefault(item => item.Serial.Equals(serial, StringComparison.OrdinalIgnoreCase));
            if (existing is not null && existing.PipelineStatus != "Queued")
                throw new EngineError("TEST-001 is already in use. Remove or rename the test item before practising.");
            if (existing is null)
            {
                var defaults = await model.EngineAsync<AddDefaults>("add_defaults");
                await model.EngineAsync<JSONValue>("add", new { serial, count = 1, caliber = "22", length = defaults.Length });
                await model.RefreshInventoryAsync();
                if (!model.Snapshot.Items.Any(item => item.Serial.Equals(serial, StringComparison.OrdinalIgnoreCase)))
                    throw new EngineError("TEST-001 was added, but the inventory could not be refreshed. Refresh and try practice again.");
                model.DidWrite("Added TEST-001 for practice");
            }
            Draft.Done.Add(SetupStep.Practice);
            if (Stash()) model.OpenBrowserJob(BrowserJobMode.Practice, [serial]);
        }
        catch (Exception ex) { localError = ex.Message; }
        finally { working = false; UpdateStatus(); }
    }
}
