using System.Globalization;
using NFADesk.Core;

namespace NFADesk.ViewModels;

public sealed class RunPresentation
{
    private readonly ActiveRun run;
    private FilingJob Job => run.Job;

    public RunPresentation(ActiveRun run)
    {
        this.run = run;
        Pages = Job.Progress.Groups.SelectMany(group => group.Pages).ToArray();
        Completed = run.Serials.Where(IsComplete).ToHashSet(StringComparer.Ordinal);
        CurrentSerial = Job.Progress.Groups.LastOrDefault(group => run.Serials.Contains(group.Serial))?.Serial
            ?? run.Serials.FirstOrDefault(serial => !Completed.Contains(serial)) ?? run.Serials.LastOrDefault();
    }

    public bool IsFiling => run.Kind is RunKind.File or RunKind.Practice;
    public IReadOnlyList<FilingState.Page> Pages { get; }
    public IReadOnlySet<string> Completed { get; }
    public string? CurrentSerial { get; }
    public FilingState.RunStep Step => Job.Progress.Step(Job.Phase);
    public string PhaseTitle => Job.Progress.RunSubtitle(Job.Phase);
    public int CompleteSections => Pages.Count(page => page.State == FilingState.PageState.Ok);
    public bool WaitingForBrowser => Job.Running && !Job.StopRequested && !Job.Progress.CurrentGroupComplete
        && Job.Phase == "browser" && (Job.Progress.YourTurn || Step == FilingState.RunStep.SignIn);

    public double Progress
    {
        get
        {
            if (!Job.Running && Job.Error is null && !Job.StopRequested) return 1;
            if (IsFiling && run.Serials.Count > 0)
            {
                var partial = Job.Running && Completed.Count < run.Serials.Count ? (double)Step / 5 : 0;
                return Math.Min(1, (Completed.Count + partial) / run.Serials.Count);
            }

            return (double)CompleteSections / Math.Max(1, Pages.Count + (Job.Running ? 1 : 0));
        }
    }

    public bool NeedsAttention => Job.Error is not null || Job.StopRequested || Job.LogError is not null
        || (IsFiling && Completed.Count < run.Serials.Count)
        || (run.Kind == RunKind.File && Job.Result?.Items.Any(item => !item.Submitted) == true);

    public string OutcomeTitle => Job.StopRequested ? "Run stopped" : NeedsAttention ? "Run needs attention"
        : run.Kind == RunKind.File ? $"Submitted · {Completed.Count} of {run.Serials.Count}" : "Run complete";

    public FilingState.Group? PreviousReadBack => Job.Progress.LastFinishedGroup
        ?? Job.Progress.Groups.LastOrDefault(group => Completed.Contains(group.Serial));

    public string BrowserHeading
    {
        get
        {
            if (Step == FilingState.RunStep.Sign) return "Verify your email code and sign in eForms.";
            var instruction = Job.Progress.BrowserInstruction.ToLowerInvariant();
            return instruction.Contains("code") && !instruction.Contains("sign in") && !instruction.Contains("log in")
                ? "Enter the emailed code in your browser." : "Continue in your browser window.";
        }
    }

    public enum Tone { Quiet, Active, Success, Failure }

    public (string Text, Tone Tone) SerialStatus(string serial)
    {
        if (Job.SubmittedNumber(serial) is { } number) return ($"Submitted · {number}", Tone.Success);
        if (Completed.Contains(serial)) return ("Practice complete", Tone.Success);

        var group = Job.Progress.Groups.LastOrDefault(group => group.Serial == serial);
        if (group?.HasFailure == true) return ("Failed · needs attention", Tone.Failure);
        if (!Job.Running)
        {
            if (serial == CurrentSerial && Job.Error is not null && !Job.StopRequested)
                return ("Failed · needs attention", Tone.Failure);
            var item = Job.Result?.Items.FirstOrDefault(item => item.Serial == serial);
            if (item is { Status: "filed", ApplicationNumber.Length: > 0 })
                return ($"Already filed · {item.ApplicationNumber}", Tone.Quiet);
            return ("Stopped", Tone.Quiet);
        }

        if (serial != CurrentSerial) return ("Up next", Tone.Quiet);
        return (Job.Progress.YourTurn || Job.Question is not null ? "Waiting for you"
            : group?.Pages.LastOrDefault()?.Name ?? PhaseTitle, Tone.Active);
    }

    private bool IsComplete(string serial) =>
        Job.SubmittedNumber(serial) is not null || run.Kind == RunKind.Practice &&
        ((!Job.Running && Job.Result is not null && Job.Error is null && !Job.StopRequested)
            || Job.Progress.Groups.Any(group => group.Serial == serial && group.Completed));

    public static string ResultStatus(FilingResult.Item item) => item.Status switch
    {
        "filed" when item.ApplicationNumber.Length > 0 => $"Already filed · {item.ApplicationNumber}",
        "pending" => "Needs attention · check the eForms dashboard before trying again",
        "" or "queued" => "Not submitted · queued",
        _ => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(item.Status.ToLower(CultureInfo.CurrentCulture))
    };

    public static string ActivityText(FilingMessage message) => message.T switch
    {
        "phase" => message.Name switch
        {
            "check" => "Checking the plan",
            "stamp" => "Preparing documents",
            "browser" => "Opening eForms",
            "result" => "Saving results",
            _ => message.Name ?? "Working"
        },
        "stamped" => $"5320.23 PDFs prepared · {message.Serial}",
        "question" => "Waiting for your answer",
        "result" => "Results saved",
        "approvals" => "Approval report received",
        "error" => message.Message ?? "Run stopped",
        _ => message.Kind switch
        {
            "expect" => $"{message.Label ?? "Field"} · {(message.Ok == true ? "matched" : "mismatch")}",
            "row" => $"Started {message.Serial ?? "item"}",
            "done" when message.Number is { } number => $"Submitted · {number}",
            _ => message.Text ?? message.Name ?? message.Kind ?? "Working"
        }
    };
}
