using System.Text.Json;
using NFADesk.Core;

namespace NFADesk.Tests;

public sealed class RunLogTests
{
    private static string Contents(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd();
    }

    private static JsonElement[] Records(string path) => Contents(path)
        .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();

    [Fact]
    public void WritesRawOutputStderrAndOnlyButtonAnswersImmediately()
    {
        using var directory = new TestDirectory();
        var date = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        using var log = new RunLog("practice", directory.Path, date);
        var raw = """{"t":"event", "kind":"warn","text":"Check ✔","unknown":42}""";
        log.Stdout(raw, date);
        Assert.Single(Records(log.Path));
        Assert.Contains(raw, Contents(log.Path));
        log.Stderr("Traceback: \"failed\"\t✔", date);
        log.Stdout("malformed output", date);
        log.Answer(1, "yesno", "y");
        log.Answer(2, "continue", "");
        log.Answer(3, "text", "private answer");
        log.Answer(4, "yesno", "private answer");
        var entries = Records(log.Path);
        Assert.Equal(5, entries.Length);
        Assert.Equal(42, entries[0].GetProperty("raw").GetProperty("unknown").GetInt32());
        Assert.Equal(date.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"), entries[0].GetProperty("timestamp").GetString());
        Assert.Equal("stderr", entries[1].GetProperty("t").GetString());
        Assert.Equal("Traceback: \"failed\"\t✔", entries[1].GetProperty("text").GetString());
        Assert.Equal("malformed output", entries[2].GetProperty("text").GetString());
        Assert.Equal("y", entries[3].GetProperty("value").GetString());
        Assert.Equal("", entries[4].GetProperty("value").GetString());
        Assert.DoesNotContain("private answer", Contents(log.Path));
    }

    [Fact]
    public void RotationKeepsNewest50AndSameSecondRunsHaveDistinctFiles()
    {
        using var directory = new TestDirectory();
        var paths = new List<string>();
        var instant = DateTimeOffset.Now;
        for (var i = 0; i < 55; i++)
        {
            using var log = new RunLog("file", directory.Path, instant);
            log.Stderr($"run {i}");
            paths.Add(log.Path);
        }
        var files = RunLog.Files(directory.Path);
        Assert.Equal(50, files.Count);
        Assert.Equal(55, paths.Distinct().Count());
        Assert.Equal(paths.TakeLast(50).Order(), files.Order());
        Assert.Equal(paths[^1], files[0]);
        Assert.False(File.Exists(paths[0]));
    }

    [Fact]
    public void ConcurrentPipesProduceCompleteRecords()
    {
        using var directory = new TestDirectory();
        using var log = new RunLog("approvals", directory.Path);
        Parallel.For(0, 100, index =>
        {
            if (index % 2 == 0) log.Stdout(Protocol.Json(new { T = "event", Index = index }));
            else log.Stderr($"line {index}");
        });
        Assert.Equal(100, Records(log.Path).Length);
    }

    [Fact]
    public void PreviewReplayAndReceiveNeverCreateLogs()
    {
        using var directory = new TestDirectory();
        var path = directory.Join("unused");
        var job = new FilingJob(logDirectory: path);
        job.Replay(RunPreviewSample.Lines);
        job.Receive("""{"t":"event","kind":"warn","text":"Example warning"}""");
        job.Finished(1);
        Assert.Null(job.LogPath);
        Assert.False(Directory.Exists(path));
    }
}
