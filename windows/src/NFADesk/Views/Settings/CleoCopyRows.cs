using Avalonia.Automation;
using Avalonia.Controls;
using FluentAvalonia.UI.Controls;
using NFADesk.Core;
using NFADesk.ViewModels;
using NFADesk.ViewModels.Settings;
using static NFADesk.Views.SettingsFields;

namespace NFADesk.Views;

internal sealed class CleoCopyRows(MainViewModel model, SettingsForm form, SettingsFields fields,
    Func<Func<Task>, Task> whileBusy, Action updateRows)
{
    internal sealed record CleoPerson(int Person, string Who, bool Set)
    {
        public string StateText => Set ? "Set" : "Not set";
        public string ChooseText => Set ? "Replace…" : "Choose…";
    }

    private sealed record CleoPeople(CleoPerson[] People);
    private sealed record CleoSaved(string Warning);

    private int request;
    private (int Person, string? Warning, string? Error)? feedback;

    public CleoPerson[] People { get; private set; } = [];
    public bool Loading { get; private set; }
    public string? LoadError { get; private set; }

    internal static string? SetupNote(bool settingsSaved, bool templateSaved)
    {
        const string next = "Then return here or add the CLEO copy in Settings.";
        if (!settingsSaved) return $"Continue setup to save your settings. {next}";
        if (!templateSaved) return $"Choose the ATF copy and continue setup to save it. {next}";
        return null;
    }

    public void ClearFeedback() => feedback = null;

    public async Task ReloadAsync()
    {
        var version = ++request;
        Loading = true;
        People = [];
        LoadError = null;
        try
        {
            var result = await model.EngineAsync<CleoPeople>("cleo_copies");
            if (version == request) People = result.People;
        }
        catch (Exception ex)
        {
            if (version == request) LoadError = ex.Message;
        }
        finally
        {
            if (version == request) Loading = false;
        }
    }

    public Control Row(CleoPerson person, string title)
    {
        var workspace = model.Workspace;
        var choose = AsyncButton(person.ChooseText, () => whileBusy(async () =>
        {
            const string prompt = "The CLEO copy of the same signed 5320.23 (its footer says \"CLEO Copy\")";
            if (await fields.PickFileAsync(["pdf"], prompt) is { } path && model.Workspace == workspace)
                await UpdateAsync(person.Person, path);
        }));
        AutomationProperties.SetName(choose, person.ChooseText);
        var remove = ViewParts.MenuItem("Remove", async () => await whileBusy(() => UpdateAsync(person.Person, null)));
        remove.IsEnabled = person.Set;
        var chip = new DocumentChip(choose, fields.Reveal, ViewParts.Overflow($"More CLEO copy actions for {title}", remove));
        var name = form.SavedTemplateName(person.Person - 1);
        var path = person.Set && workspace is not null && !string.IsNullOrEmpty(name)
            ? Path.Combine(workspace, "forms", Path.GetFileNameWithoutExtension(name) + ".cleo.pdf") : "";
        var warning = feedback is { } result && result.Person == person.Person ? result.Warning : null;
        fields.SetDocument(chip, path, string.IsNullOrEmpty(warning) ? new(person.StateText, person.Set) : new(warning, false));
        return Labeled(title, chip, focus: choose);
    }

    public void AddFeedback(StackPanel panel, int? person = null)
    {
        if (LoadError is not null) panel.Children.Add(FilingControls.ErrorNotice(LoadError));
        if (feedback is not { } result || person is not null && person != result.Person) return;
        if (result.Warning is { Length: > 0 }) panel.Children.Add(ViewParts.Notice(InfoBarSeverity.Warning, result.Warning));
        if (result.Error is not null) panel.Children.Add(FilingControls.ErrorNotice(result.Error));
    }

    private async Task UpdateAsync(int person, string? path)
    {
        ClearFeedback();
        try
        {
            if (path is null) await model.EngineAsync<Ignored>("cleo_copy_remove", new { person });
            else feedback = (person, (await model.EngineAsync<CleoSaved>("cleo_copy_set", new { person, path })).Warning, null);
        }
        catch (Exception ex) { feedback = (person, null, ex.Message); }
        await ReloadAsync();
        updateRows();
    }
}
