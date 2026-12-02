using System.Text.Json;
using NFADesk.Core;
using NFADesk.ViewModels;

namespace NFADesk.Tests;

public sealed class FilingDraftTests
{
    [Fact]
    public async Task DraftChangesRejectOutOfOrderPreviewResponses()
    {
        var pending = new TaskCompletionSource<AddPreview>();
        var preview = new FilingPreview<AddPreview>();
        var old = preview.RefreshAsync(TimeSpan.Zero, () => pending.Task);
        Assert.True(preview.Loading);
        Assert.False(preview.IsCurrent);

        var expected = new AddPreview(["A102"], []);
        await preview.RefreshAsync(TimeSpan.Zero, () => Task.FromResult(expected));
        pending.SetResult(new AddPreview(["A101"], []));
        await old;

        Assert.True(preview.IsCurrent);
        Assert.Same(expected, preview.Value);

        await preview.RefreshAsync(TimeSpan.Zero, () => Task.FromException<AddPreview>(new EngineError("Preview failed")));
        Assert.False(preview.IsCurrent);
        Assert.False(preview.Loading);
        Assert.Equal("Preview failed", preview.Error);
    }

    [Fact]
    public void SwitchingPresetsResetsPicksAndSerializesEngineFieldNames()
    {
        var draft = new FilingPresetDraft();
        var variant = new SubmissionPreset.Variant("short", "Short", "Model", "12",
            [new("30", ".30"), new("22", ".22")]);
        draft.Select(new SubmissionPreset("pack", "Design pack", [variant]));
        Assert.True(draft.IsInitialProblem("Pick at least one model and how many of each."));
        draft.SetCount("short", 3);
        draft.SetCaliber("short", "22");
        Assert.False(draft.IsInitialProblem("Pick at least one model and how many of each."));
        var request = draft.Parameters("A101", "na");
        Assert.Equal(new FilingPresetDraft.Pick("short", 3, "22"), Assert.Single(request.Picks));

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(request, Engine.Json));
        Assert.Equal("pack", json.RootElement.GetProperty("preset").GetString());
        Assert.Equal("na", json.RootElement.GetProperty("model_mode").GetString());
        Assert.Equal("A101", json.RootElement.GetProperty("serial").GetString());

        draft.Select(new SubmissionPreset("new", "Other pack", [variant]));
        Assert.Equal(new FilingPresetDraft.Pick("short", 0, "30"), Assert.Single(draft.Parameters("A101", "keep").Picks));
        Assert.Equal(new FilingPresetDraft.Pick("short", 3, "22"), Assert.Single(request.Picks));
    }

    [Fact]
    public async Task NfaDraftRequiresFilledFieldsAndCurrentValidationWithoutServerProblems()
    {
        var draft = new FilingNfaDraft();
        var preview = new FilingPreview<FilingNfaDraft.Check>();
        var noErrors = new FilingNfaDraft.Check([], "");
        Assert.Equal("Caliber", draft.Unit);
        Assert.Equal("UNITED STATES", draft["mfr_country"]);
        draft["type"] = "SHORT BARRELED SHOTGUN";
        Assert.Equal("Gauge", draft.Unit);
        Assert.False(draft.Filled);
        foreach (var key in new[] { "serial_number", "mfr_name", "mfr_address", "model", "caliber", "barrel_length", "overall_length" })
            draft[key] = "example";
        Assert.True(draft.Filled);
        Assert.False(draft.CanAdd(preview, saving: false));
        await preview.RefreshAsync(TimeSpan.Zero, () => Task.FromResult(noErrors with { ServerProblem = "Server unavailable" }));
        Assert.False(draft.CanAdd(preview, saving: false));
        await preview.RefreshAsync(TimeSpan.Zero, () => Task.FromResult(noErrors));
        Assert.True(draft.CanAdd(preview, saving: false));
        Assert.False(draft.CanAdd(preview, saving: true));
        draft["serial_number"] = " ";
        Assert.False(draft.CanAdd(preview, saving: false));
    }

    [Fact]
    public void NfaDraftOnlyShowsErrorsForEditedFieldsAndFormWideProblems()
    {
        var draft = new FilingNfaDraft { ["serial_number"] = "A101" };
        var check = new FilingNfaDraft.Check(new()
        {
            ["serial_number"] = "Already used",
            ["model"] = "Required",
            ["type"] = "Unsupported",
            ["other"] = "Check settings"
        }, "");
        var visible = draft.VisibleErrors(check);
        Assert.Equal(["other", "serial_number", "type"], visible.Keys.Order());
        var request = draft.Parameters();
        draft["serial_number"] = "A102";
        Assert.Equal("A101", request["serial_number"]);
    }

    [Fact]
    public void FormatsQueueNoticesAndKeepsOnlyAsciiApplicationDigits()
    {
        Assert.Equal("Added A101", FilingSheetText.AddedSerials(["A101"]));
        Assert.Equal("Added A101 – A103 (3)", FilingSheetText.AddedSerials(["A101", "A102", "A103"]));
        Assert.Equal("00123", FilingSheetText.ApplicationNumber("00-12 3\u0661\uFF11"));
        Assert.Equal("12/02/2026", FilingSheetText.SignatureDate(new DateTime(2026, 12, 2)));
        Assert.Equal("Pending", FilingSheetText.Status("filed"));
        Assert.Equal("Needs attention", FilingSheetText.Status("pending"));
    }
}
