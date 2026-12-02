using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NFADesk.Core;

public enum SetupStep
{
    Helper = 1, Install, Disclaimer, WhoFiles, You, OtherPeople, Documents, Eligibility, Cleo, Options, Check, Practice
}

public static class SetupSteps
{
    public static string Title(this SetupStep step) => step switch
    {
        SetupStep.Helper => "Helper",
        SetupStep.Install => "Install",
        SetupStep.Disclaimer => "Before you begin",
        SetupStep.WhoFiles => "Who files",
        SetupStep.You => "You",
        SetupStep.OtherPeople => "Other people",
        SetupStep.Documents => "Documents",
        SetupStep.Eligibility => "Eligibility",
        SetupStep.Cleo => "CLEO",
        SetupStep.Options => "Options",
        SetupStep.Check => "Check setup",
        SetupStep.Practice => "Practice",
        _ => throw new ArgumentOutOfRangeException(nameof(step))
    };

    public static string Group(this SetupStep step) => (int)step switch
    {
        <= 3 => "GET READY",
        <= 5 => "YOUR TRUST",
        <= 8 => "PEOPLE & DOCUMENTS",
        <= 10 => "FILING DETAILS",
        _ => "CHECK & PRACTICE"
    };

    public static IEnumerable<SetupStep> Steps(bool individual) =>
        Enum.GetValues<SetupStep>().Where(step => !individual || step != SetupStep.OtherPeople);

    public static SetupStep? Next(this SetupStep step, bool individual) =>
        Steps(individual).Where(candidate => candidate > step).Select(candidate => (SetupStep?)candidate).FirstOrDefault();

    public static SetupStep? Previous(this SetupStep step, bool individual) =>
        Steps(individual).Where(candidate => candidate < step).Select(candidate => (SetupStep?)candidate).LastOrDefault();

    public static SetupStep Fixing(string message)
    {
        var text = message.ToLowerInvariant();
        if (Contains(text, "python", "chromium", "browser")) return SetupStep.Install;
        if (text.Contains("helper folder")) return SetupStep.Helper;
        if (text.Contains("disclaimer")) return SetupStep.Disclaimer;
        if (Contains(text, "5320", "photo", "fingerprint", ".eft", "supporting document", "trust document")) return SetupStep.Documents;
        if (Contains(text, "question", "11.", "eligibility")) return SetupStep.Eligibility;
        if (text.Contains("cleo")) return SetupStep.Cleo;
        if (text.Contains("responsible person")) return SetupStep.OtherPeople;
        if (Contains(text, "you:", "birth", "residence", "responsible_persons.0", "race", "sex")) return SetupStep.You;
        if (Contains(text, "trust name", "trust.name")) return SetupStep.WhoFiles;
        if (Contains(text, "backup", "description", "model", "length")) return SetupStep.Options;
        return SetupStep.Check;
    }

    internal static bool Contains(string text, params string[] terms) => terms.Any(text.Contains);
}

public sealed class SetupDraft
{
    public SetupStep Step { get; set; } = SetupStep.Helper;
    public HashSet<SetupStep> Done { get; init; } = [];
    public JSONValue? Settings { get; set; }
    public string NewTemplate { get; set; } = "";
    public Dictionary<string, string> Copies { get; set; } = [];
    public bool Accepted { get; set; }
    public bool CleoRead { get; set; }
    public bool Finished { get; set; }

    [JsonIgnore] public bool Individual => Settings?.At("applicant_type")?.Text == "individual";
    [JsonIgnore] public int CompletedCount => Math.Min(12, Done.Count + (Individual && !Done.Contains(SetupStep.OtherPeople) ? 1 : 0));
    [JsonIgnore] public SetupStep ResumeStep => Individual && Step == SetupStep.OtherPeople ? SetupStep.Documents : Step;

    public static string? Banner(SetupDraft? draft, bool configured, IEnumerable<SetupCheck> problems)
    {
        var count = problems.Count(check => check.Level != "ok");
        if (configured && count > 0) return $"Setup needs attention: {count} items";
        if (draft is { Finished: false }) return $"Finish setup ({draft.CompletedCount} of 12)";
        return configured ? null : "Finish setup (0 of 12)";
    }
}

public sealed class SetupDraftStore(string? directory = null)
{
    public string PathFor(string? workspace)
    {
        var key = workspace is null ? "no-workspace" : Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspace));
        if (OperatingSystem.IsWindows()) key = key.ToUpperInvariant();
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(directory ?? Platform.Current.SetupDirectory, hash + ".json");
    }

    public SetupDraft? Read(string? workspace)
    {
        var path = PathFor(workspace);
        return File.Exists(path) ? JsonSerializer.Deserialize<SetupDraft>(File.ReadAllBytes(path), Engine.Json) : null;
    }

    public void Write(SetupDraft draft, string? workspace) => PrivateJsonFile.Write(PathFor(workspace), draft);
}

public enum InstallPhase { Starting, Python, Dependencies, Browser, Complete }

public static class InstallPhases
{
    public static string Title(this InstallPhase phase) => phase switch
    {
        InstallPhase.Starting => "Preparing the installer",
        InstallPhase.Python => "Private Python environment",
        InstallPhase.Dependencies => "Helper dependencies",
        InstallPhase.Browser => "Browser for eForms",
        InstallPhase.Complete => "Installation complete",
        _ => throw new ArgumentOutOfRangeException(nameof(phase))
    };

    public static InstallPhase Parse(string output, InstallPhase current = InstallPhase.Starting)
    {
        var text = output.ToLowerInvariant();
        var found = current;
        if (SetupSteps.Contains(text, "installed. run ./atf", "installed. run atf", @"installed. run .\atf")) found = InstallPhase.Complete;
        else if (SetupSteps.Contains(text, "playwright install", "chromium", "chrome for testing", "ffmpeg")) found = InstallPhase.Browser;
        else if (SetupSteps.Contains(text, "pip install", "requirements.txt")) found = InstallPhase.Dependencies;
        else if (SetupSteps.Contains(text, "getting uv", "getting python", "using python", ".venv", "-m venv")) found = InstallPhase.Python;
        return found > current ? found : current;
    }
}
