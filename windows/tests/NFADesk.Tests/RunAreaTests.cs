using NFADesk.Core;
using NFADesk.ViewModels;

namespace NFADesk.Tests;

public sealed class RunAreaTests
{
    [Fact]
    public void SampleShowsFinishedCurrentAndUpcomingItems()
    {
        var serials = Enumerable.Range(12, 5).Select(n => $"EX1-{n:0000}").ToArray();
        var run = new ActiveRun(RunKind.File, serials);
        run.Job.Replay(RunPreviewSample.Lines);

        var state = new RunPresentation(run);
        Assert.Equal("EX1-0013", state.CurrentSerial);
        Assert.Equal("EX1-0012", Assert.Single(state.Completed));
        Assert.Equal("EX1-0012", state.PreviousReadBack?.Serial);
        Assert.Equal((1 + 4.0 / 5) / 5, state.Progress, 9);
        Assert.Equal("Submitted · 2026-EXAMPLE-0012", state.SerialStatus("EX1-0012").Text);
        Assert.Equal("Waiting for you", state.SerialStatus("EX1-0013").Text);
        Assert.Equal("Up next", state.SerialStatus("EX1-0014").Text);
        Assert.True(state.WaitingForBrowser);
        Assert.Equal("Verify your email code and sign in eForms.", state.BrowserHeading);
    }

    [Fact]
    public void StoppingKeepsConfirmedSubmissionAndDoesNotCountOldNumberOrPendingItem()
    {
        var run = new ActiveRun(RunKind.File, ["A", "B", "C"]);
        var job = run.Job;
        job.Replay([
            """{"t":"phase","name":"browser"}""",
            """{"t":"event","kind":"row","serial":"A"}""",
            """{"t":"event","kind":"done","number":"NEW"}""",
            """{"t":"event","kind":"row","serial":"C"}""",
            """{"t":"event","kind":"section","name":"Certify"}""",
            """{"t":"event","kind":"banner","text":"Signed & submitted. Verify in the browser."}"""
        ]);
        job.StopRequested = true;
        Assert.False(new RunPresentation(run).WaitingForBrowser);

        job.Receive("""{"t":"result","items":[{"serial":"B","status":"filed","application_number":"OLD","submitted":false},{"serial":"C","status":"pending","application_number":"","submitted":false}]}""");
        job.Finished(130);

        var state = new RunPresentation(run);
        Assert.True(state.NeedsAttention);
        Assert.Equal("Run stopped", state.OutcomeTitle);
        Assert.Equal("A", Assert.Single(state.Completed));
        Assert.Equal("Submitted · NEW", state.SerialStatus("A").Text);
        Assert.Equal("Already filed · OLD", state.SerialStatus("B").Text);
        Assert.Equal("Stopped", state.SerialStatus("C").Text);
        Assert.Equal("Needs attention · check the eForms dashboard before trying again",
            RunPresentation.ResultStatus(job.Result!.Items[1]));
    }

    [Fact]
    public void PracticeCanCompleteWithoutASubmission()
    {
        var run = new ActiveRun(RunKind.Practice, ["A"]);
        run.Job.Replay([
            """{"t":"phase","name":"browser"}""",
            """{"t":"event","kind":"row","serial":"A"}""",
            """{"t":"result","items":[],"packets":[],"cleo_later":0}"""
        ]);
        run.Job.Finished(0);

        var state = new RunPresentation(run);
        Assert.False(state.NeedsAttention);
        Assert.Equal("Run complete", state.OutcomeTitle);
        Assert.Equal("Practice complete", state.SerialStatus("A").Text);
        Assert.Null(run.Job.SubmittedNumber("A"));
    }

    [Fact]
    public void ReadOnlyProgressCountsFinishedSections()
    {
        var run = new ActiveRun(RunKind.Approvals, []);
        run.Job.Replay([
            """{"t":"phase","name":"browser"}""",
            """{"t":"event","kind":"section","name":"Searching APPROVED Form 1s"}""",
            """{"t":"event","kind":"section","name":"Checking submitted Form 1s"}"""
        ]);
        var state = new RunPresentation(run);
        Assert.False(state.IsFiling);
        Assert.Equal(1, state.CompleteSections);
        Assert.Equal(1d / 3, state.Progress, 9);
    }

    [Theory]
    [InlineData("""{"t":"phase","name":"stamp"}""", "Preparing documents")]
    [InlineData("""{"t":"event","kind":"expect","label":"Caliber","want":"X","got":"Y","ok":false}""", "Caliber · mismatch")]
    [InlineData("""{"t":"question","id":2,"kind":"yesno","text":"Continue?"}""", "Waiting for your answer")]
    [InlineData("""{"t":"event","kind":"done","number":"DEMO-123"}""", "Submitted · DEMO-123")]
    [InlineData("""{"t":"future"}""", "Working")]
    public void FormatsActivityLikeRunMode(string line, string expected) =>
        Assert.Equal(expected, RunPresentation.ActivityText(FilingMessage.Parse(line)));

    [Fact]
    public void PracticeHonorsFirstPreselectionAndGuardsBrowserLaunch()
    {
        var selection = new BrowserJobSelection(BrowserJobMode.Practice,
            [Item("A", ""), Item("B", "queued"), Item("C", "filed")], ["B", "C"]);
        Assert.Equal("B", selection.PracticeSerial);
        Assert.Null(selection.Prepare(false, false, true, false));
        Assert.Null(selection.Prepare(true, true, true, false));
        Assert.Null(selection.Prepare(true, false, false, false));
        Assert.Null(selection.Prepare(true, false, true, true));

        var request = Assert.IsType<BrowserJobSelection.Request>(selection.Prepare(true, false, true, false));
        Assert.Equal(RunKind.Practice, request.Kind);
        Assert.Equal("B", Assert.Single(request.Serials));
        Assert.Equal("B", request.Payload["serial"]);
        Assert.Equal(true, request.Payload["confirmed"]);

        selection.PracticeSerial = "C";
        Assert.Null(selection.Prepare(true, false, true, false));
    }

    [Fact]
    public void PracticeFallsBackToFirstQueuedItemAndRequiresOneToStart()
    {
        var items = new[] { Item("A", ""), Item("B", "queued"), Item("C", "filed") };
        var selection = new BrowserJobSelection(BrowserJobMode.Practice, items, ["C", "B"]);
        Assert.Equal("A", selection.PracticeSerial);
        var empty = new BrowserJobSelection(BrowserJobMode.Practice, [items[2]], []);
        Assert.Null(empty.Prepare(true, false, true, false));
    }

    [Fact]
    public void PacketsPreserveInventoryOrderAndCanSkipBrowserFetch()
    {
        var items = new[] { Item("A", "filed"), Item("B", "queued"), Item("C", "pending") };
        var selection = new BrowserJobSelection(BrowserJobMode.CleoPackets, items, ["C", "B", "A"]);
        Assert.Equal("Open the browser", selection.StartLabel);
        selection.Fetch = false;

        var request = Assert.IsType<BrowserJobSelection.Request>(selection.Prepare(true, false, true, false));
        Assert.Equal(RunKind.CleoPackets, request.Kind);
        Assert.Equal(["A", "C"], request.Serials);
        Assert.Equal(false, request.Payload["fetch"]);
        Assert.Equal("Make the packets", selection.StartLabel);
        selection.Picked.Clear();
        Assert.Null(selection.Prepare(true, false, true, false));

        var defaults = new BrowserJobSelection(BrowserJobMode.CleoPackets, items, []);
        Assert.Equal(["A", "C"], defaults.Prepare(true, false, true, false)!.Serials);
    }

    [Fact]
    public void ApprovalsRequireDeliberateConfirmationAndNoSerialSelection()
    {
        var selection = new BrowserJobSelection(BrowserJobMode.Approvals, [], []);
        Assert.Null(selection.Prepare(false, false, true, false));
        var request = Assert.IsType<BrowserJobSelection.Request>(selection.Prepare(true, false, true, false));
        Assert.Equal(RunKind.Approvals, request.Kind);
        Assert.Empty(request.Serials);
        Assert.Equal(true, request.Payload["confirmed"]);
    }

    [Fact]
    public void InventoryRefreshKeepsIneligibleSelectionsOutOfTheRequest()
    {
        var practice = new BrowserJobSelection(BrowserJobMode.Practice, [Item("A", "queued")], []);
        practice.UpdateItems([Item("A", "filed")]);
        Assert.Null(practice.Prepare(true, false, true, false));

        var packets = new BrowserJobSelection(BrowserJobMode.CleoPackets, [Item("A", "filed"), Item("B", "pending")], []);
        packets.UpdateItems([Item("A", "approved"), Item("B", "pending")]);
        Assert.Equal("B", Assert.Single(packets.Prepare(true, false, true, false)!.Serials));
    }

    private static InventoryItem Item(string serial, string status) =>
        new(serial, serial, "suppressor", "9mm", "6.62", status, "", "", "", "", "", "", false, "");
}
