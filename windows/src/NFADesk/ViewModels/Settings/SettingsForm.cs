using System.Globalization;
using System.Runtime.CompilerServices;
using NFADesk.Core;

[assembly: InternalsVisibleTo("NFADesk.Tests")]
[assembly: InternalsVisibleTo("Screenshots")]

namespace NFADesk.ViewModels.Settings;

internal sealed class SettingsForm
{
    internal static JSONValue EmptyObject => JSONValue.Object(new Dictionary<string, JSONValue>());
    private JSONValue baseline = EmptyObject;
    private int validationRequest;
    private int revision;

    public JSONValue Settings { get; private set; } = EmptyObject;
    public SettingsOptions Options { get; private set; } = new();
    public bool Exists { get; private set; } = true;
    public bool TemplateExists { get; private set; }
    public string NewTemplate { get; private set; } = "";
    public Dictionary<string, string> Copies { get; private set; } = [];
    public bool Accepted { get; private set; }
    public bool Loaded { get; private set; }
    public string? Error { get; set; }
    public string[] Problems { get; private set; } = [];
    public bool Saved { get; private set; }
    public SettingsValidation Validation { get; private set; } = new();
    public event Action? Edited;

    public bool Dirty => Loaded && (Settings != baseline || NewTemplate.Length != 0 || Copies.Count != 0 || Accepted);
    public bool IsTrust => Text("applicant_type") != "individual";
    public IReadOnlyList<JSONValue> People => Settings.At("responsible_persons")?.Items ?? [];
    public string Text(string path) => Settings.At(path)?.Text ?? "";
    public JSONValue Person(int index) => Settings.At($"responsible_persons.{index}") ?? EmptyObject;
    public bool Flag(string path) => Settings.At(path) != JSONValue.Bool(false);
    public void Set(string path, JSONValue value) => Replace(Settings.Set(path, value));
    public void SetText(string path, string text) => Set(path, JSONValue.String(text));

    private void Replace(JSONValue settings)
    {
        if (Settings == settings) return;
        Settings = settings;
        Changed();
    }

    private void Changed()
    {
        revision++;
        Saved = false;
        Edited?.Invoke();
    }

    public void Accept(bool accepted)
    {
        if (Accepted == accepted) return;
        Accepted = accepted;
        Changed();
    }

    public void SelectTemplate(int index, string path)
    {
        if (index == 0) NewTemplate = path;
        else if (path.Length == 0) Copies.Remove(CopyKey(index));
        else Copies[CopyKey(index)] = path;
        Changed();
    }

    public static string CopyKey(int index) => (index + 1).ToString(CultureInfo.InvariantCulture);

    internal string? SavedTemplateName(int index) => index == 0 ? "5320.23.pdf" : baseline.At($"responsible_persons.{index}.template")?.Text;

    internal bool HasSavedAtfTemplate(int index, string? workspace)
    {
        if (workspace is null) return false;
        if (index == 0)
            return TemplateExists && NewTemplate.Length == 0 && File.Exists(Path.Combine(workspace, "forms", "5320.23.pdf"));

        var key = $"responsible_persons.{index}.template";
        var saved = SavedTemplateName(index);
        return !string.IsNullOrWhiteSpace(saved) && saved == Text(key) && !Copies.ContainsKey(CopyKey(index)) &&
            File.Exists(Path.Combine(workspace, "forms", saved));
    }

    public void SetPerson(int index, JSONValue person, string copy)
    {
        if (index > 0 && People.Count == 0)
            Settings = Settings.Set("responsible_persons", JSONValue.Array([EmptyObject]));
        Settings = Settings.Set($"responsible_persons.{index}", person);
        SelectTemplate(index, copy);
    }

    public void RemovePerson(int index)
    {
        if (index <= 0 || index >= People.Count) return;
        Settings = Settings.Set("responsible_persons", JSONValue.Array(
            People.Where((_, current) => current != index)));
        var shifted = new Dictionary<string, string>();
        foreach (var (key, path) in Copies)
        {
            if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || number == index + 1) continue;
            shifted[CopyKey(number > index + 1 ? number - 2 : number - 1)] = path;
        }
        Copies = shifted;
        Changed();
    }

    public void AddPerson()
    {
        var people = People.Count == 0 ? [EmptyObject] : People;
        Set("responsible_persons", JSONValue.Array(people.Append(EmptyObject)));
    }

    public void Restore(SetupDraft draft)
    {
        if (draft.Settings is { } settings)
        {
            Settings = settings;
            NewTemplate = draft.NewTemplate;
            Copies = new(draft.Copies);
        }
        Accepted = Exists || draft.Accepted;
        if (People.Count == 0) Settings = Settings.Set("responsible_persons", JSONValue.Array([EmptyObject]));
        revision++;
    }

    public void Stash(SetupDraft draft)
    {
        draft.Settings = Settings;
        draft.NewTemplate = NewTemplate;
        draft.Copies = new(Copies);
        draft.Accepted = Accepted;
    }

    internal void Install(SettingsPayload payload)
    {
        Settings = baseline = payload.Settings;
        Options = payload.Options;
        Exists = payload.Exists;
        TemplateExists = payload.Template;
        NewTemplate = "";
        Copies = [];
        Accepted = false;
        Loaded = true;
        if (Text("applicant_type").Length == 0)
            Settings = Settings.Set("applicant_type", JSONValue.String(payload.ApplicantType));
        foreach (var (path, value) in new Dictionary<string, string>
        {
            ["firearm.model"] = "N/A", ["firearm.overall_length"] = "12",
            ["files.trust_document_desc"] = "TRUST", ["firearm.description"] = Options.DefaultDescription
        })
            if (Text(path).Length == 0) Settings = Settings.Set(path, JSONValue.String(value));
        revision++;
    }

    public void RestoreFirearmDefaults()
    {
        Replace(Settings.Set("firearm.model", JSONValue.String("N/A"))
            .Set("firearm.overall_length", JSONValue.String("12"))
            .Set("firearm.description", JSONValue.String(Options.DefaultDescription)));
    }

    public async Task LoadAsync(MainViewModel model)
    {
        try
        {
            Install(await model.EngineAsync<SettingsPayload>("settings_get"));
            Error = null;
            Problems = [];
            Saved = false;
            Validation = new();
        }
        catch (Exception ex) { Error = ex.Message; }
    }

    private object Parameters() => new
    {
        settings = Settings, new_template = NewTemplate,
        copies = new Dictionary<string, string>(Copies), accept_disclaimer = Accepted
    };

    public async Task<bool> ValidateAsync(MainViewModel model, CancellationToken token = default)
    {
        var request = ++validationRequest;
        var workspace = model.Workspace;
        var before = revision;
        bool Current() => !token.IsCancellationRequested && request == validationRequest &&
            before == revision && model.Workspace == workspace;
        try
        {
            var result = await model.EngineAsync<SettingsValidation>("settings_validate", Parameters());
            if (!Current()) return false;
            Validation = result;
            Error = null;
            return result.Errors.Length == 0;
        }
        catch (Exception ex)
        {
            if (Current()) Error = ex.Message;
            return false;
        }
    }

    internal sealed record TemplateRead(Dictionary<string, JSONValue> Values);
    internal sealed record SaveResult(string[] Problems);
    private sealed record CleoSet(string? Warning);

    public static async Task<Dictionary<string, JSONValue>> ReadTemplateAsync(MainViewModel model, string path, bool person) =>
        (await model.EngineAsync<TemplateRead>("settings_read_template", new { path, person })).Values;

    public void ApplyTemplate(IReadOnlyDictionary<string, JSONValue> values, int index = 0, bool replacing = true) =>
        Replace(SettingsTemplate.Apply(Settings, values, Exists, index, replacing));

    /// <summary>CLEO copies made by the in-app 5320.23 builder (person index -> PDF), set right after the next save,
    /// once that person's ATF copy is saved (cleo_copy_set test-stamps against it).</summary>
    public Dictionary<int, string> PendingCleo { get; } = [];

    public async Task SaveAsync(MainViewModel model)
    {
        var workspace = model.Workspace;
        Error = null;
        Saved = false;
        Problems = [];
        try
        {
            if (!await ValidateAsync(model))
            {
                Error ??= string.Join("\n", Validation.Errors);
                return;
            }
            if (workspace != model.Workspace) return;
            var result = await model.EngineAsync<SaveResult>("settings_save", Parameters());
            if (workspace != model.Workspace) return;
            Exists = true;
            try
            {
                var payload = await model.EngineAsync<SettingsPayload>("settings_get");
                if (workspace != model.Workspace) return;
                Install(payload);
            }
            catch (Exception ex)
            {
                baseline = Settings;
                TemplateExists |= NewTemplate.Length != 0;
                NewTemplate = "";
                Copies = [];
                Accepted = false;
                Error = $"Settings saved, but could not reload: {ex.Message}";
            }
            Problems = result.Problems;
            foreach (var (index, cleo) in PendingCleo.ToArray())
            {
                try { await model.EngineAsync<CleoSet>("cleo_copy_set", new { person = index + 1, path = cleo }); }
                catch (Exception ex) { Problems = [.. Problems, $"CLEO copy not added: {ex.Message}"]; }
            }
            PendingCleo.Clear();
            Saved = true;
            model.DidWrite("Settings saved");
        }
        catch (Exception ex) { Error = ex.Message.Replace("; ", "\n"); }
    }

    private static string[] AnswerKey(string path, string question) => [.. path.Split('.'), question];
    public string Answer(string path, string question) => Settings.At(AnswerKey(path, question))?.Text ?? "";
    public void Answer(string path, string question, string value) =>
        Replace(Settings.Set(AnswerKey(path, question), JSONValue.String(value)));

    private IEnumerable<string> EligibilityPaths => IsTrust
        ? Enumerable.Range(0, Math.Max(1, People.Count)).Select(index => $"responsible_persons.{index}.answers")
        : ["individual.answers"];

    public bool EligibilityComplete => Options.Questions.Length != 0
        && EligibilityPaths.All(path => Options.Questions.All(question => Answer(path, question.Id) == "No"));
    public bool EligibilityYes => EligibilityPaths.Any(path => Options.Questions.Any(question => Answer(path, question.Id) == "Yes"));

    public static bool BornInUs(JSONValue person) =>
        (person.At("place_of_birth.country")?.Text.Trim().ToUpperInvariant() ?? "") is
            "" or "US" or "USA" or "UNITED STATES" or "UNITED STATES OF AMERICA";

    public static JSONValue SetBirthMode(JSONValue person, bool bornInUs) =>
        person.Set("place_of_birth.country", JSONValue.String(bornInUs ? "United States of America" : ""))
            .Set("place_of_birth.state", JSONValue.String(""));

    public static IEnumerable<string> Races(JSONValue? value) =>
        value is { } race && race.Items.Count > 0 ? race.Items.Select(item => item.Text) :
        value?.Text is { Length: > 0 } single ? [single] : [];

    public static JSONValue SetRace(JSONValue person, string race, bool selected)
    {
        var races = Races(person.At("race")).Where(value => value != race).ToList();
        if (selected) races.Add(race);
        return person.Set("race", races.Count == 1
            ? JSONValue.String(races[0]) : JSONValue.Array(races.Select(JSONValue.String)));
    }
}
