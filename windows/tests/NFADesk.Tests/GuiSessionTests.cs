using NFADesk.Core;
using static NFADesk.Tests.Protocol;

namespace NFADesk.Tests;

public sealed class GuiSessionTests
{
    [Fact]
    public void AnsiRendererSplitsLinesAndDropsEscapes()
    {
        var r = new AnsiRenderer();
        r.Feed("\u001b[32m✔\u001b[0m Saved\nsecond ");
        r.Feed("half\u001b[");
        r.Feed("1mbold\u001b[0m\n");
        Assert.Equal(new[] { "✔ Saved", "second halfbold" }, r.AllLines.Select(line => line.Text));
        Assert.Equal(32, r.Lines[0].Runs[0].Style.Color);
        Assert.True(r.Lines[1].Runs[^1].Style.Bold);
    }

    [Fact]
    public void AnsiRendererCarriageReturnRedrawsAndOscIsSkipped()
    {
        var r = new AnsiRenderer();
        r.Feed("10%\r50%\r100%\n\u001b]8;id=1;https://example.com\u001b\\link\u001b]8;;\u001b\\\n");
        Assert.Equal(new[] { "100%", "link" }, r.AllLines.Select(line => line.Text));
    }

    [Fact]
    public void AnsiRendererClear()
    {
        var r = new AnsiRenderer();
        r.Feed("a\nb");
        r.Clear();
        Assert.Empty(r.AllLines);
    }

    [Fact]
    public void AskEventDecodes()
    {
        var prompt = Event("""{"t":"ask","id":3,"kind":"select","message":"What next?","error":null,"choices":[{"title":"Inventory","disabled":null,"checked":false},{"title":"Build","disabled":"none approved","checked":false}],"default_index":1}""").Prompt;
        Assert.NotNull(prompt);
        Assert.Equal(BridgePrompt.PromptKind.Select, prompt.Kind);
        Assert.Equal(2, prompt.Choices.Length);
        Assert.Equal("none approved", prompt.Choices[1].Disabled);
        Assert.Equal(1, prompt.DefaultIndex);
        Assert.False(prompt.Deliberate);
    }

    [Fact]
    public void DeliberateConfirmDecodes()
    {
        var prompt = Event("""{"t":"ask","id":4,"kind":"confirm","message":"Confirm and open the browser?","error":null,"default_bool":false,"deliberate":true}""").Prompt;
        Assert.NotNull(prompt);
        Assert.Equal(BridgePrompt.PromptKind.Confirm, prompt.Kind);
        Assert.True(prompt.Deliberate);
        Assert.False(prompt.DefaultBool);
    }

    [Fact]
    public void UnknownKindIsIgnored() => Assert.Null(Event("""{"t":"ask","id":5,"kind":"password","message":"PIN"}""").Prompt);

    [Fact]
    public void FilingStateTicksPagesReadsAndYourTurn()
    {
        var f = new FilingState();
        f.Apply(Event("""{"t":"filing","kind":"row","serial":"A101","caliber":"30"}"""));
        f.Apply(Event("""{"t":"filing","kind":"section","name":"Applicant"}"""));
        f.Apply(Event("""{"t":"filing","kind":"expect","label":"Caliber","want":"30","got":"30","ok":true}"""));
        f.Apply(Event("""{"t":"filing","kind":"section","name":"Certify"}"""));
        Assert.Equal(new[] { FilingState.PageState.Ok, FilingState.PageState.Running }, f.Groups[0].Pages.Select(p => p.State));
        f.Apply(Event("""{"t":"filing","kind":"banner","text":"Signed"}"""));
        Assert.True(f.YourTurn);
        Assert.All(f.Groups[0].Pages, p => Assert.Equal(FilingState.PageState.Ok, p.State));
        f.Apply(Event("""{"t":"filing","kind":"done","serial":"A101","number":"…6789"}"""));
        Assert.False(f.YourTurn);
        Assert.Equal("…6789", f.Groups[0].Number);
        f.Apply(Event("""{"t":"filing","kind":"row","serial":"A102","caliber":"30"}"""));
        f.Apply(Event("""{"t":"filing","kind":"section","name":"Firearm"}"""));
        f.Apply(Event("""{"t":"filing","kind":"error","text":"Caliber mismatch: not submitting"}"""));
        Assert.True(f.Groups[1].Failed);
        Assert.Equal("Caliber mismatch: not submitting", Assert.Single(f.Groups[1].Notes).Text);
        Assert.Equal(2, f.Groups.Count);
    }

    [Fact]
    public void SectionsWithoutARowGoToASessionGroup()
    {
        var f = new FilingState();
        f.Apply(Event("""{"t":"filing","kind":"section","name":"Searching APPROVED Form 1s"}"""));
        f.End();
        var group = Assert.Single(f.Groups);
        Assert.Equal("", group.Serial);
        Assert.Equal(FilingState.PageState.Stopped, Assert.Single(group.Pages).State);
    }
}
