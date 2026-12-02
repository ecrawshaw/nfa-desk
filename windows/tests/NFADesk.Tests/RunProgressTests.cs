using NFADesk.Core;
using static NFADesk.Core.FilingState;
using static NFADesk.Tests.Protocol;

namespace NFADesk.Tests;

public sealed class RunProgressTests
{
    private const string SubmitBanner = "Signed & submitted. In the browser: enter the 6-digit code from your email and click Verify, then enter your eForms PIN and click Submit. Waiting up to 15 min...";

    private static BridgeEvent Section(string page) => new() { T = "event", Kind = "section", Name = page };

    [Fact]
    public void StepperUsesExplicitPagesAndDoesNotInferSigningFromABanner()
    {
        var state = new FilingState();
        Assert.Equal(RunStep.Prepare, state.Step("check"));
        Assert.Equal(RunStep.Prepare, state.Step("stamp"));
        Assert.Equal(RunStep.SignIn, state.Step("browser"));
        state.Apply(Event("""{"t":"event","kind":"banner","text":"Sign in to eForms"}"""));
        Assert.Equal(RunStep.SignIn, state.Step("browser"));
        Assert.Equal("Sign in to eForms", state.BrowserInstruction);
        (string Page, RunStep Expected)[] sections =
        [
            ("Sign in", RunStep.SignIn), ("Applicant", RunStep.FillAndVerify),
            ("An unfamiliar form page", RunStep.FillAndVerify), ("Electronic Documents", RunStep.Upload),
            ("Upload attachments", RunStep.Upload), ("Certify", RunStep.Sign), ("Sign & Submit", RunStep.Sign)
        ];
        foreach (var (page, expected) in sections)
        {
            state.Apply(Section(page));
            Assert.Equal(expected, state.Step("browser"));
        }
        Assert.Empty(state.BrowserInstruction);
    }

    [Fact]
    public void RealItemSequencesThroughStateAndJobReplay()
    {
        var job = new FilingJob();
        var state = new FilingState();
        void Replay(string line)
        {
            job.Replay([line]);
            var parsed = Event(line);
            if (parsed.T == "event") state.Apply(parsed);
            Assert.Equal(Json(state), Json(job.Progress));
            Assert.Null(job.Error);
        }
        Replay("""{"t":"phase","name":"browser"}""");
        Assert.Equal(RunStep.SignIn, state.Step(job.Phase));
        string[] attachments = ["Trust document", "Attachments"];
        for (var i = 0; i < attachments.Length; i++)
        {
            Replay(Json(new { T = "event", Kind = "row", Serial = $"A{i}" }));
            Assert.Equal(i == 0 ? RunStep.SignIn : RunStep.FillAndVerify, state.Step(job.Phase));
            Assert.False(state.CurrentGroupComplete);
            (string Page, RunStep Expected)[] sections =
            [
                ("Applicant type", RunStep.FillAndVerify), ("Intended use", RunStep.FillAndVerify),
                ("Application", RunStep.FillAndVerify), ("Applicant", RunStep.FillAndVerify),
                ("Responsible person", RunStep.FillAndVerify), ("Responsible person 2", RunStep.FillAndVerify),
                ("CLEO", RunStep.FillAndVerify), ("Firearm: manufacturer", RunStep.FillAndVerify),
                ("Firearm: details", RunStep.FillAndVerify), ("Firearm: supporting documents", RunStep.Upload),
                (attachments[i], RunStep.Upload), ("Read-back check", RunStep.Upload), ("Certify", RunStep.Sign)
            ];
            var previous = state.Step(job.Phase);
            foreach (var (page, expected) in sections)
            {
                Replay(Json(Section(page)));
                Assert.Equal(expected, state.Step(job.Phase));
                Assert.True(expected >= previous);
                previous = expected;
                var subtitle = page == "Read-back check" ? "Checking every field before signing"
                    : expected == RunStep.Sign ? "Signing"
                    : $"{(expected == RunStep.Upload ? "Uploading" : "Filling")}: {page}";
                Assert.Equal(subtitle, state.RunSubtitle(job.Phase));
            }
            Replay(Json(new { T = "event", Kind = "banner", Text = SubmitBanner }));
            Assert.True(state.YourTurn);
            Assert.Equal(SubmitBanner, state.BrowserInstruction);
            Assert.Equal(RunStep.Sign, state.Step(job.Phase));
            Assert.False(state.StepComplete(RunStep.Sign, job.Phase));
            Replay(Json(new { T = "event", Kind = "done", Number = $"2026-{i}" }));
            Assert.True(state.CurrentGroupComplete);
            Assert.False(state.YourTurn);
            Assert.Empty(state.BrowserInstruction);
            Assert.Equal($"Submitted · 2026-{i}", state.RunSubtitle(job.Phase));
            Assert.All(Enum.GetValues<RunStep>(), step => Assert.True(state.StepComplete(step, job.Phase)));
        }
        Replay(Json(Section("CLEO copies of the Form 1s")));
        Replay("""{"t":"event","kind":"step","text":"Downloading CLEO copies"}""");
        Replay("""{"t":"question","id":42,"kind":"continue","text":"Press Enter to log out and close the browser..."}""");
        Assert.Equal(RunStep.Sign, state.Step(job.Phase));
        Assert.Equal("Submitted · 2026-1", state.RunSubtitle(job.Phase));
        Assert.All(Enum.GetValues<RunStep>(), step => Assert.True(state.StepComplete(step, job.Phase)));
        Assert.True(job.Question?.IsBrowserFinish);
        Assert.Equal(42, job.Question?.Id);
        Assert.True(job.Running);
        Replay("""{"t":"phase","name":"result"}""");
        Assert.Equal("Submitted · 2026-1", state.RunSubtitle(job.Phase));
    }

    [Fact]
    public void SubmitBannerAdvancesToSignAndLateSectionsCannotRegress()
    {
        var state = new FilingState();
        state.Apply(Section("Applicant"));
        state.Apply(new BridgeEvent { T = "event", Kind = "banner", Text = SubmitBanner });
        Assert.Equal(RunStep.Sign, state.Step("browser"));
        state.Apply(Section("Applicant"));
        Assert.Equal(RunStep.Sign, state.Step("browser"));
        state.Apply(Section("Trust document"));
        Assert.Equal(RunStep.Sign, state.Step("browser"));
    }

    [Theory]
    [InlineData("continue", "Press Enter to log out and close the browser...", true)]
    [InlineData("continue", "Continue?", false)]
    [InlineData("yesno", "Log out and close the browser?", false)]
    public void FinishQuestionRequiresContinueAndLogoutInstruction(string kind, string text, bool finish) =>
        Assert.Equal(finish, FilingMessage.Parse(Json(new { T = "question", Kind = kind, Id = 7, Text = text })).IsBrowserFinish);

    [Fact]
    public void PracticeDoneWithoutANumberAndPreviousFinishedItemAreSeparateFromCurrent()
    {
        var state = new FilingState();
        state.Apply(Event("""{"t":"event","kind":"row","serial":"A101"}"""));
        state.Apply(Event("""{"t":"event","kind":"expect","label":"Model","want":"EX1","got":"EX1","ok":true}"""));
        state.Apply(Event("""{"t":"event","kind":"done"}"""));
        Assert.True(state.Groups[0].Completed);
        Assert.Null(state.Groups[0].Number);
        state.Apply(Event("""{"t":"event","kind":"row","serial":"A102"}"""));
        Assert.Equal("A101", state.LastFinishedGroup?.Serial);
        Assert.Equal("Model", Assert.Single(state.LastFinishedGroup!.Reads).Label);
        Assert.False(state.Groups[1].Completed);
    }

    [Fact]
    public void FailureWithNoPageAndReadMismatchAreNotVerified()
    {
        var state = new FilingState();
        state.Apply(Event("""{"t":"event","kind":"row","serial":"A101"}"""));
        state.Apply(Event("""{"t":"event","kind":"error","text":"Could not prepare item"}"""));
        Assert.True(state.Groups[0].HasFailure);
        Assert.Null(state.LastFinishedGroup);
        state.Apply(Event("""{"t":"event","kind":"row","serial":"A102"}"""));
        state.Apply(Event("""{"t":"event","kind":"expect","label":"Caliber","want":"30","got":"9","ok":false}"""));
        Assert.True(state.Groups[1].HasFailure);
    }

    [Fact]
    public void ReadOnlySuccessClosesSectionButInterruptionKeepsItStopped()
    {
        var state = new FilingState();
        var interrupted = new FilingState();
        var e = Section("Searching APPROVED Form 1s");
        state.Apply(e);
        interrupted.Apply(e);
        state.Finish(successfully: true);
        interrupted.Finish(successfully: false);
        Assert.Equal(PageState.Ok, state.Groups[0].Pages[0].State);
        Assert.Equal(PageState.Stopped, interrupted.Groups[0].Pages[0].State);
        Assert.Null(state.Groups[0].Number);
        Assert.False(state.YourTurn);
    }

    [Fact]
    public void JobRecordsReceiptTimesAndAllEventFieldsForRunMode()
    {
        var job = new FilingJob();
        var first = DateTimeOffset.FromUnixTimeSeconds(10);
        var second = first.AddSeconds(2);
        job.Receive("""{"t":"phase","name":"browser"}""", first);
        job.Receive("""{"t":"event","kind":"row","serial":"A101","caliber":"30"}""", second);
        job.Receive("""{"t":"event","kind":"expect","label":"Model","want":"EX1","got":"EX1","ok":true}""", second);
        Assert.Equal("browser", job.Phase);
        Assert.Equal(new[] { first, second, second }, job.Activity.Select(entry => entry.Date));
        Assert.Equal(new[] { 0, 1, 2 }, job.Activity.Select(entry => entry.Id));
        Assert.Equal(2, job.Events.Count);
        Assert.Equal("30", job.Progress.Groups[0].Caliber);
        Assert.Equal("EX1", job.Progress.Groups[0].Reads[0].Want);
        Assert.Null(job.SubmittedNumber("A101"));
    }

    [Fact]
    public void SubmittedNumberPrefersDoneAndFallsBackOnlyToSubmittedResults()
    {
        var job = new FilingJob();
        job.Receive("""{"t":"event","kind":"row","serial":"A101"}""");
        job.Receive("""{"t":"event","kind":"done","number":"NEW-123"}""");
        job.Receive("""{"t":"result","items":[{"serial":"A101","status":"filed","application_number":"OLD-123","submitted":false},{"serial":"A102","status":"filed","application_number":"456","submitted":true},{"serial":"A103","status":"pending","application_number":"789","submitted":false}]}""");
        Assert.Equal("NEW-123", job.SubmittedNumber("A101"));
        Assert.Equal("456", job.SubmittedNumber("A102"));
        Assert.Null(job.SubmittedNumber("A103"));
        Assert.Null(job.SubmittedNumber("missing"));
    }

    [Fact]
    public void FailedRefileAndLegacyResultsDoNotClaimSubmission()
    {
        var job = new FilingJob();
        job.Receive("""{"t":"event","kind":"row","serial":"A101"}""");
        job.Receive("""{"t":"event","kind":"error","text":"Read-back failed"}""");
        job.Receive("""{"t":"result","items":[{"serial":"A101","status":"filed","application_number":"OLD-123","submitted":false},{"serial":"A102","status":"filed","application_number":"OLD-456"},{"serial":"A103","status":"filed","application_number":"OLD-789","submitted":null},{"serial":"A104","status":"filed","application_number":"","submitted":true}]}""");
        foreach (var serial in new[] { "A101", "A102", "A103", "A104" })
            Assert.Null(job.SubmittedNumber(serial));
        Assert.All(job.Result!.Items.Take(3), item => Assert.False(item.Submitted));
        Assert.True(job.Progress.Groups[0].HasFailure);
    }

    [Fact]
    public void MalformedReplayDoesNotMutateProgressAndQuestionsKeepTheirKinds()
    {
        var job = new FilingJob();
        Assert.Throws<System.Text.Json.JsonException>(() => job.Receive("not JSON"));
        Assert.Empty(job.Activity);
        foreach (var kind in new[] { "continue", "yesno", "text" })
        {
            job.Receive(Json(new { T = "question", Kind = kind, Id = 7, Text = "Confirm this detail" }));
            Assert.Equal(kind, job.Question?.Kind);
            Assert.Equal(7, job.Question?.Id);
        }
        Assert.Empty(job.Events);
        job.Interrupt();
        Assert.False(job.StopRequested);
    }

    [Fact]
    public void ApprovalsReportIsACompleteOutcomeWithoutAFilingResult()
    {
        var job = new FilingJob();
        job.Receive(Json(Section("Searching APPROVED Form 1s")));
        job.Receive("""{"t":"approvals","total":0,"suppressors":0,"other_nfa":"","unreadable":0,"matched":[],"differs":[],"unknown":[],"disapproved":[],"marked_disapproved":[],"correction":[],"unsure":[],"pending_submitted":[],"recorded_filed":[],"waiting":[],"updated":0,"added":0,"new_nfa":0,"misread":0,"sent_to_server":0,"alerts":[]}""");
        job.Finished(0);
        Assert.NotNull(job.Approvals);
        Assert.Null(job.Result);
        Assert.Null(job.Error);
        Assert.False(job.Running);
        Assert.Equal(PageState.Ok, job.Progress.Groups[0].Pages[0].State);
    }

    [Fact]
    public void FinishQuestionAndResultKeepRunActiveUntilProcessExits()
    {
        var job = new FilingJob();
        job.Replay(["""{"t":"phase","name":"browser"}"""]);
        job.Receive("""{"t":"event","kind":"row","serial":"A101"}""");
        job.Receive("""{"t":"event","kind":"done","number":"123"}""");
        job.Receive("""{"t":"question","id":1,"kind":"continue","text":"Press Enter to log out and close the browser..."}""");
        Assert.True(job.Running);
        Assert.True(job.Question?.IsBrowserFinish);
        job.Receive("""{"t":"result","items":[],"packets":[],"cleo_later":0}""");
        Assert.True(job.Running);
        Assert.NotNull(job.Question);
        Assert.Equal("123", job.SubmittedNumber("A101"));
        job.Finished(0);
        Assert.False(job.Running);
        Assert.Null(job.Question);
        Assert.Null(job.Error);
    }

    [Fact]
    public void UnexpectedExitPreservesSubmittedNumbersAndStopsUnfinishedSections()
    {
        var job = new FilingJob();
        job.Receive("""{"t":"event","kind":"row","serial":"A101"}""");
        job.Receive("""{"t":"event","kind":"done","number":"123"}""");
        job.Receive("""{"t":"event","kind":"row","serial":"A102"}""");
        job.Receive(Json(Section("Firearm")));
        job.Receive("""{"t":"question","id":1,"kind":"continue","text":"Continue?"}""");
        job.Receive("""{"t":"result","items":[],"packets":[],"cleo_later":0}""");
        job.Finished(130);
        Assert.Equal("123", job.SubmittedNumber("A101"));
        Assert.NotNull(job.Error);
        Assert.Null(job.Question);
        Assert.Equal(PageState.Stopped, job.Progress.Groups[^1].Pages[^1].State);
    }
}
