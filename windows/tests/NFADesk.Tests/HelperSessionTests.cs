using System.Diagnostics;
using NFADesk.Core;

namespace NFADesk.Tests;

public sealed class HelperSessionTests
{
    private sealed class TestSession : HelperSession
    {
        public TaskCompletionSource<string> Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<string> Events { get; } = [];
        public Task<int> Start(ProcessStartInfo command) => Launch(command);

        protected override void ReadStdout(string line)
        {
            if (!Ready.TrySetResult(line)) Events.Add(line);
        }
    }

    [Fact]
    public async Task LiveChildSeesTheStopFileAndExitsBeforeTheForceQuitOffer()
    {
        using var directory = new TestDirectory();
        ProcessStartInfo command;
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(directory.Join("job.cmd"), """
                @echo off
                echo %NFADESK_STOP_FILE%
                for /l %%i in (1,1,8) do (
                    if exist "%NFADESK_STOP_FILE%" goto stopped
                    ping -n 2 127.0.0.1 >nul
                )
                exit /b 1
                :stopped
                echo cleaned up
                exit /b 0
                """);
            command = Platform.Command("cmd.exe", directory.Path, "/d", "/c", "job.cmd");
        }
        else
        {
            command = Platform.Command("/bin/sh", directory.Path, "-c", """
                printf '%s\n' "$NFADESK_STOP_FILE"
                for i in 1 2 3 4 5 6 7 8; do
                    if [ -f "$NFADESK_STOP_FILE" ]; then
                        printf 'cleaned up\n'
                        exit 0
                    fi
                    sleep 1
                done
                exit 1
                """);
        }

        var session = new TestSession();
        var completion = session.Start(command);
        var path = await session.Ready.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(session.Running);
        Assert.False(File.Exists(path));
        session.Interrupt();
        Assert.True(session.StopRequested);
        Assert.False(session.CanForceQuit);
        Assert.Equal(0, await completion.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal("cleaned up", Assert.Single(session.Events));
        Assert.False(session.Running);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task FinishesWhenAGrandchildKeepsTheOutputPipeOpen()
    {
        using var directory = new TestDirectory();
        // The helper exits at once, but a child it started (like the browser driver) still holds stdout and stderr.
        var command = OperatingSystem.IsWindows()
            ? Platform.Command("cmd.exe", directory.Path, "/d", "/c", "start /b ping -n 30 127.0.0.1 & echo started")
            : Platform.Command("/bin/sh", directory.Path, "-c", "sleep 30 & echo started");
        var session = new TestSession();
        var watch = Stopwatch.StartNew();
        var completion = session.Start(command);
        Assert.Equal("started", await session.Ready.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Equal(0, await completion.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15));
        Assert.False(session.Running);
    }
}
