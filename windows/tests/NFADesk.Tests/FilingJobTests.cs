using System.Text.Json;
using NFADesk.Core;
using static NFADesk.Tests.Protocol;

namespace NFADesk.Tests;

public sealed class FilingJobTests
{
    [Fact]
    public void AnsweredClearsOnlyTheMatchingQuestion()
    {
        var job = new FilingJob();
        job.Receive("""{"t":"phase","name":"browser"}""");
        job.Receive("""{"t":"question","id":7,"kind":"continue","text":"Log in to eForms in the browser window."}""");
        job.Receive("""{"t":"answered","id":6}""");
        Assert.Equal(7, job.Question?.Id);
        job.Receive("""{"t":"answered","id":7}""");
        Assert.Null(job.Question);
        Assert.Equal(7, job.Activity[^1].Message.Id);
        Assert.Equal("answered", job.Activity[^1].Message.T);
        Assert.Equal("browser", job.Phase);
        Assert.Null(job.Error);
    }

    [Fact]
    public void ReplayUsesLiveProtocolWithoutAProcess()
    {
        var job = new FilingJob();
        job.Replay([]);
        Assert.False(job.Running);
        job.Replay(["""{"t":"future"}"""]);
        Assert.False(job.Running);
        job.Replay(RunPreviewSample.Lines);
        Assert.True(job.Running);
        Assert.Equal("browser", job.Phase);
        Assert.Equal(Enumerable.Range(12, 5).Select(i => $"EX1-00{i}"), job.StampedSerials);
        Assert.Equal(RunPreviewSample.Lines.Length + 1, job.Activity.Count);
        Assert.Equal("EX1-0012", job.Progress.LastFinishedGroup?.Serial);
        Assert.Equal("2026-EXAMPLE-0012", job.SubmittedNumber("EX1-0012"));
        Assert.Equal(4, job.Progress.LastFinishedGroup?.Reads.Count);
        Assert.All(job.Progress.LastFinishedGroup!.Reads, read => Assert.True(read.Ok));
        Assert.Equal("EX1-0013", job.Progress.Groups[^1].Serial);
        Assert.True(job.Progress.YourTurn);
        Assert.Equal(FilingState.RunStep.Sign, job.Progress.Step(job.Phase));
        Assert.Equal("yesno", job.Question?.Kind);
        job.Answer(1, "yes");
        Assert.Equal(1, job.Question?.Id);
        Assert.Null(job.Error);
        job.Interrupt();
        Assert.False(job.StopRequested);
        job.Replay(["""{"t":"result","items":[],"packets":[],"cleo_later":0}"""]);
        Assert.False(job.Running);
        Assert.NotNull(job.Result);
    }

    [Fact]
    public void ProtocolLinesAndAllEventFields()
    {
        string[] lines =
        [
            """{"t":"phase","name":"stamp"}""",
            """{"t":"stamped","serial":"A101","people":2}""",
            """{"t":"event","kind":"expect","text":"Read-back","serial":"A101","caliber":"30","label":"Model","want":"EX1","got":"EX1","ok":true,"number":"123456","name":"Firearm"}""",
            """{"t":"question","id":7,"kind":"yesno","text":"Continue? [y/n]"}""",
            """{"t":"result","items":[{"serial":"A101","status":"filed","application_number":"123456"}],"packets":[{"person":1,"path":"/tmp/cleo.pdf","applications":1,"missing":[]}],"cleo_later":0}""",
            """{"t":"error","message":"Stopped. The browser was logged out and closed."}"""
        ];
        var messages = lines.Select(FilingMessage.Parse).ToArray();
        Assert.Equal("stamp", messages[0].Name);
        Assert.Equal(2, messages[1].People);
        var e = messages[2];
        Assert.Equal("expect", e.Kind);
        Assert.Equal("Read-back", e.Text);
        Assert.Equal("A101", e.Serial);
        Assert.Equal("30", e.Caliber);
        Assert.Equal("Model", e.Label);
        Assert.Equal("EX1", e.Want);
        Assert.Equal("EX1", e.Got);
        Assert.True(e.Ok);
        Assert.Equal("123456", e.Number);
        Assert.Equal("Firearm", e.Name);
        Assert.Equal(7, messages[3].Id);
        Assert.Equal("yesno", messages[3].Kind);
        Assert.Equal("123456", Assert.Single(messages[4].Items!).ApplicationNumber);
        Assert.Equal("/tmp/cleo.pdf", Assert.Single(messages[4].Packets!).Path);
        Assert.Equal(0, messages[4].CleoLater);
        Assert.Equal("Stopped. The browser was logged out and closed.", messages[5].Message);
    }

    [Fact]
    public void FramingAcrossEveryByteIncludingUnicodeAndFinalLine()
    {
        var parser = new FilingLineParser();
        var lines = new List<string>();
        foreach (var value in """{"t":"event","kind":"info","text":"Checked ✔"}"""u8) lines.AddRange(parser.Feed([value]));
        foreach (var value in "\r\n\n"u8) lines.AddRange(parser.Feed([value]));
        foreach (var value in """{"t":"phase","name":"result"}"""u8) lines.AddRange(parser.Feed([value]));
        Assert.Single(lines);
        lines.AddRange(parser.Feed([], finish: true));
        Assert.Equal(2, lines.Count);
        Assert.Equal("Checked ✔", FilingMessage.Parse(lines[0]).Text);
        Assert.Equal("result", FilingMessage.Parse(lines[1]).Name);
        Assert.Empty(parser.Feed([], finish: true));
    }

    [Fact]
    public void MalformedLineThrowsAndUnknownFieldsAreTolerated()
    {
        Assert.Throws<JsonException>(() => FilingMessage.Parse("not JSON"));
        Assert.Equal("future", FilingMessage.Parse("""{"t":"future","extra":123}""").T);
        foreach (var kind in new[] { "continue", "yesno", "text" })
        {
            var line = Json(new { T = "question", Id = 1, Kind = kind, Text = "1. First\n2. Second" });
            Assert.Equal("1. First\n2. Second", FilingMessage.Parse(line).Text);
        }
    }
}
