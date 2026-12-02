namespace NFADesk.Core;

/// <summary>The helper's filing events as displayed in the progress panel.</summary>
public sealed class FilingState
{
    public enum PageState { Running, Ok, Failed, Stopped }
    public enum RunStep { Prepare, SignIn, FillAndVerify, Upload, Sign }
    public sealed record Page(int Id, string Name, PageState State);
    public sealed record Read(int Id, string Label, string Want, string Got, bool Ok);
    public sealed record Note(int Id, bool Warning, string Text);

    public sealed class Group(int id, string serial, string caliber)
    {
        public int Id { get; } = id;
        public string Serial { get; } = serial;
        public string Caliber { get; } = caliber;
        internal List<Page> PageList { get; } = [];
        internal List<Read> ReadList { get; } = [];
        internal List<Note> NoteList { get; } = [];
        public IReadOnlyList<Page> Pages => PageList;
        public IReadOnlyList<Read> Reads => ReadList;
        public IReadOnlyList<Note> Notes => NoteList;
        public string? Number { get; internal set; }
        public bool Completed { get; internal set; }
        public RunStep Step { get; internal set; } = RunStep.SignIn;
        public bool IsComplete => Completed || Number is not null;
        public bool Failed => Pages.Any(page => page.State == PageState.Failed);
        public bool HasFailure => Failed || Notes.Any(note => !note.Warning) || Reads.Any(read => !read.Ok);
    }

    private readonly List<Group> groups = [];
    private int nextId;
    public IReadOnlyList<Group> Groups => groups;
    public bool YourTurn { get; private set; }
    public string BrowserInstruction { get; private set; } = "";
    public bool CurrentGroupComplete => groups.LastOrDefault()?.IsComplete == true;
    public Group? LastFinishedGroup => groups.LastOrDefault(group => group.IsComplete);

    public RunStep Step(string phase) => phase is "browser" or "result"
        ? groups.LastOrDefault()?.Step ?? RunStep.SignIn : RunStep.Prepare;
    public bool StepComplete(RunStep step, string phase) => CurrentGroupComplete || step < Step(phase);

    public string RunSubtitle(string phase)
    {
        if (groups.LastOrDefault() is { IsComplete: true } group)
            return string.IsNullOrEmpty(group.Number) ? "Complete" : $"Submitted · {group.Number}";
        var page = groups.LastOrDefault()?.Pages.LastOrDefault()?.Name ?? "";
        return phase switch
        {
            "check" => "Checking the filing plan",
            "stamp" => "Preparing and checking documents",
            "browser" or "result" => Step(phase) switch
            {
                RunStep.SignIn => "Documents prepared. Let's get you signed in.",
                RunStep.FillAndVerify => $"Filling: {page}",
                RunStep.Upload when page == "Read-back check" => "Checking every field before signing",
                RunStep.Upload => $"Uploading: {page}",
                RunStep.Sign => "Signing",
                _ => "Preparing the session"
            },
            _ => "Preparing the session"
        };
    }

    private static RunStep StepFor(string page) => page.ToLowerInvariant() switch
    {
        "sign in" or "sign-in" or "log in" or "login" or "authentication" => RunStep.SignIn,
        "applicant type" or "intended use" or "application" or "applicant" or "responsible person" or "cleo"
            or "firearm: manufacturer" or "firearm: details" => RunStep.FillAndVerify,
        var name when name.StartsWith("responsible person ", StringComparison.Ordinal) => RunStep.FillAndVerify,
        "firearm: supporting documents" or "trust document" or "attachments" or "read-back check" => RunStep.Upload,
        "certify" or "sign" => RunStep.Sign,
        var name when SetupSteps.Contains(name, "sign &", "sign and", "signing", "submit") => RunStep.Sign,
        var name when SetupSteps.Contains(name, "upload", "attachment", "electronic document", "supporting document") => RunStep.Upload,
        _ => RunStep.FillAndVerify
    };

    public void Finish(bool successfully)
    {
        ClosePage(successfully ? PageState.Ok : PageState.Stopped);
        YourTurn = false;
        BrowserInstruction = "";
    }

    public void End()
    {
        ClosePage(PageState.Stopped);
        YourTurn = false;
    }

    private Group Current()
    {
        if (groups.Count == 0) groups.Add(new Group(++nextId, "", ""));
        return groups[^1];
    }

    private void ClosePage(PageState state)
    {
        if (groups.LastOrDefault() is not { } current) return;
        for (var i = 0; i < current.PageList.Count; i++)
            if (current.PageList[i].State == PageState.Running)
                current.PageList[i] = current.PageList[i] with { State = state };
    }

    public void Apply(BridgeEvent e)
    {
        if (e.Kind is "row" or "section" or "done" or "error") BrowserInstruction = "";
        switch (e.Kind)
        {
            case "row":
                ClosePage(PageState.Ok);
                var group = new Group(++nextId, e.Serial ?? "", e.Caliber ?? "");
                if (groups.Any(previous => previous.Step > RunStep.SignIn)) group.Step = RunStep.FillAndVerify;
                groups.Add(group);
                YourTurn = false;
                break;
            case "section":
                ClosePage(PageState.Ok);
                var current = Current();
                var name = e.Name ?? e.Text ?? "";
                var step = StepFor(name);
                if (!current.IsComplete && step > current.Step) current.Step = step;
                current.PageList.Add(new Page(++nextId, name, PageState.Running));
                YourTurn = false;
                break;
            case "expect":
                Current().ReadList.Add(new Read(++nextId, e.Label ?? "", e.Want ?? "", e.Got ?? "", e.Ok ?? false));
                break;
            case "banner":
                ClosePage(PageState.Ok);
                BrowserInstruction = e.Text ?? "";
                if (BrowserInstruction.Contains("signed & submitted", StringComparison.OrdinalIgnoreCase))
                    Current().Step = RunStep.Sign;
                YourTurn = !CurrentGroupComplete;
                break;
            case "done":
                ClosePage(PageState.Ok);
                var completed = Current();
                completed.Number = e.Number;
                completed.Completed = true;
                completed.Step = RunStep.Sign;
                YourTurn = false;
                break;
            case "error":
                ClosePage(PageState.Failed);
                Current().NoteList.Add(new Note(++nextId, false, e.Text ?? ""));
                YourTurn = false;
                break;
            case "warn":
                Current().NoteList.Add(new Note(++nextId, true, e.Text ?? ""));
                break;
        }
    }
}

public static class RunSteps
{
    public static string Title(this FilingState.RunStep step) => step switch
    {
        FilingState.RunStep.Prepare => "Prepare",
        FilingState.RunStep.SignIn => "Sign in",
        FilingState.RunStep.FillAndVerify => "Fill & verify",
        FilingState.RunStep.Upload => "Upload",
        FilingState.RunStep.Sign => "Sign",
        _ => throw new ArgumentOutOfRangeException(nameof(step))
    };
}
