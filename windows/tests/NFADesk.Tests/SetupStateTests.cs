using System.Text.Json;
using NFADesk.Core;

namespace NFADesk.Tests;

public sealed class SetupStateTests
{
    [Fact]
    public void OrderAndIndividualSkip()
    {
        Assert.Equal(new[] { "Helper", "Install", "Before you begin", "Who files", "You", "Other people", "Documents",
            "Eligibility", "CLEO", "Options", "Check setup", "Practice" }, Enum.GetValues<SetupStep>().Select(step => step.Title()));
        Assert.Equal(12, SetupSteps.Steps(false).Count());
        Assert.Equal(11, SetupSteps.Steps(true).Count());
        Assert.Equal(SetupStep.Documents, SetupStep.You.Next(true));
        Assert.Equal(SetupStep.You, SetupStep.Documents.Previous(true));
        Assert.True(SetupStep.Documents < SetupStep.Cleo);
        Assert.Null(SetupStep.Practice.Next(false));
    }

    [Fact]
    public void DraftResumesAnswersFilesAcceptanceAndCompletedStepsPerWorkspace()
    {
        using var root = new TestDirectory();
        var store = new SetupDraftStore(root.Join("drafts"));
        var first = root.Join("invented", "helper-one");
        var second = root.Join("invented", "helper-two");
        var draft = new SetupDraft
        {
            Step = SetupStep.Cleo,
            Done = [SetupStep.Helper, SetupStep.Install, SetupStep.Documents],
            Settings = JSONValue.Null.Set("trust.name", JSONValue.String("Example Family Trust")),
            NewTemplate = "/invented/template.pdf",
            Copies = new() { ["2"] = "/invented/person.pdf" },
            Accepted = true, CleoRead = true
        };
        store.Write(draft, first);
        var restored = store.Read(first);
        Assert.NotNull(restored);
        Assert.Equal(JsonSerializer.Serialize(draft, Engine.Json), JsonSerializer.Serialize(restored, Engine.Json));
        Assert.Null(store.Read(second));
        Assert.NotEqual(store.PathFor(first), store.PathFor(null));
        Assert.DoesNotContain("helper-one", Path.GetFileName(store.PathFor(first)));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(store.PathFor(first)));
        draft.Settings = draft.Settings?.Set("applicant_type", JSONValue.String("individual"));
        draft.Step = SetupStep.OtherPeople;
        Assert.Equal(SetupStep.Documents, draft.ResumeStep);
    }

    [Fact]
    public void BannerCountsAndConfiguredWorkspace()
    {
        Assert.Null(SetupDraft.Banner(null, true, []));
        var draft = new SetupDraft { Done = [SetupStep.Helper, SetupStep.Install, SetupStep.Disclaimer] };
        Assert.Equal("Finish setup (3 of 12)", SetupDraft.Banner(draft, false, []));
        draft.Settings = JSONValue.Null.Set("applicant_type", JSONValue.String("individual"));
        Assert.Equal(4, draft.CompletedCount);
        draft.Done.Add(SetupStep.OtherPeople);
        Assert.Equal(4, draft.CompletedCount);
        SetupCheck[] checks = [new("ok", "Python", "Ready"), new("fail", "Photo", "Missing"), new("warn", "Backups", "Old")];
        Assert.Equal("Setup needs attention: 2 items", SetupDraft.Banner(draft, true, checks));
        draft.Finished = true;
        Assert.Null(SetupDraft.Banner(draft, true, []));
    }

    [Theory]
    [InlineData("Responsible person 2: photo not found", SetupStep.Documents)]
    [InlineData("CLEO state: Pick a state", SetupStep.Cleo)]
    [InlineData("You: date of birth", SetupStep.You)]
    [InlineData("Browser (Chromium) not installed", SetupStep.Install)]
    [InlineData("questions not answered 11.M.1", SetupStep.Eligibility)]
    public void FixTargets(string message, SetupStep step) => Assert.Equal(step, SetupSteps.Fixing(message));

    [Fact]
    public void ActualInstallerOutputIncludingQuietCommandsAndProgressDoesNotRegress()
    {
        var phase = InstallPhase.Starting;
        (string Line, InstallPhase Expected)[] lines =
        [
            ("Getting uv 0.13.6 (it installs a private Python for this folder)...", InstallPhase.Python),
            ("Getting Python 3.13 for this folder...", InstallPhase.Python),
            ("Using the existing .venv (Python 3.13.2)", InstallPhase.Python),
            ("+ .venv/bin/python -m pip install --quiet --upgrade pip", InstallPhase.Dependencies),
            ("+ .venv/bin/python -m pip install --quiet -r requirements.txt", InstallPhase.Dependencies),
            ("+ .venv/bin/python -m playwright install chromium", InstallPhase.Browser),
            ("Downloading Chrome for Testing 142.0", InstallPhase.Browser),
            ("+ .venv/bin/python --version", InstallPhase.Browser),
            ("Installed. Run ./atf to set up your trust (first run) and file.", InstallPhase.Complete)
        ];
        foreach (var (line, expected) in lines)
        {
            phase = InstallPhases.Parse(line, phase);
            Assert.Equal(expected, phase);
        }
        Assert.Equal(InstallPhase.Python, InstallPhases.Parse("Couldn't make the .venv folder"));
        Assert.Equal(InstallPhase.Starting, InstallPhases.Parse("unrelated output"));
        Assert.Equal(InstallPhase.Complete, InstallPhases.Parse(@"Installed. Run .\atf.cmd to set up your trust."));
    }

    [Fact]
    public void SharedTemplateFillingPreservesCorrectionsAndHandlesOtherPeople()
    {
        var settings = JSONValue.Null.Set("firearm.model", JSONValue.String("N/A"))
            .Set("cleo.official", JSONValue.String("Edited official"));
        var answers = new Dictionary<string, JSONValue>
        {
            ["firearm.model"] = JSONValue.String("EXAMPLE"),
            ["trust.name"] = JSONValue.String("Example Family Trust"),
            ["cleo.official"] = JSONValue.String("Sheriff Alex Smith")
        };
        settings = SettingsTemplate.Apply(settings, answers, exists: false, replacing: false);
        Assert.Equal("EXAMPLE", settings.At("firearm.model")?.Text);
        Assert.Equal("Example Family Trust", settings.At("trust.name")?.Text);
        Assert.Equal("Edited official", settings.At("cleo.official")?.Text);
        settings = SettingsTemplate.Apply(settings, answers, exists: false);
        Assert.Equal("Sheriff Alex Smith", settings.At("cleo.official")?.Text);
        settings = SettingsTemplate.Apply(settings, new Dictionary<string, JSONValue>
        {
            ["first_name"] = JSONValue.String("John"),
            ["home_address.city"] = JSONValue.String("Example City")
        }, exists: false, person: 1);
        Assert.Equal("John", settings.At("responsible_persons.1.first_name")?.Text);
        Assert.Equal("Example City", settings.At("responsible_persons.1.home_address.city")?.Text);
    }
}
