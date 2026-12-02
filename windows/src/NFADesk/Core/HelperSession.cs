using System.Diagnostics;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NFADesk.Core;

/// <summary>Owns a redirected child, its stdin and both output streams through exit.</summary>
public abstract partial class HelperSession : ObservableObject
{
    private Process? process;
    private StopFile? stopFile;
    private CancellationTokenSource? stopDelay;

    [ObservableProperty] private bool running;
    [ObservableProperty] private bool stopRequested;
    [ObservableProperty] private bool canForceQuit;
    [ObservableProperty] private string? processError;

    public Task<int>? Completion { get; private set; }
    public static TimeSpan DrainTimeout { get; } = TimeSpan.FromSeconds(3);

    protected Task<int> Launch(ProcessStartInfo info, string? initialLine = null, bool keepInputOpen = true)
    {
        if (process is not null) throw new InvalidOperationException("A helper session is already running.");
        ProcessError = null;
        StopRequested = false;
        CanForceQuit = false;
        Engine.Redirect(info);
        var stop = new StopFile();
        stop.Attach(info);

        Process child;
        try { child = Process.Start(info) ?? throw new EngineError("Couldn't start the helper."); }
        catch
        {
            stop.Dispose();
            throw;
        }

        process = child;
        stopFile = stop;
        Running = true;
        return Completion = ObserveAsync(child, initialLine, keepInputOpen);
    }

    private async Task<int> ObserveAsync(Process child, string? initialLine, bool keepInputOpen)
    {
        // Start the three reads before sending any input. Each continuation runs on the caller's context.
        await Task.Yield();
        var output = ReadAsync(child.StandardOutput, line => { if (ReferenceEquals(process, child)) ReadStdout(line); });
        var error = ReadStderrAsync(child.StandardError);
        var exit = child.WaitForExitAsync();
        try
        {
            if (initialLine is not null) SendLine(initialLine);
            if (!keepInputOpen) child.StandardInput.Close();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            ProcessError = ex.Message;
            Interrupt();
        }

        try
        {
            await exit;
            // A grandchild (the browser driver) can inherit the pipes and keep them open after the helper exits.
            // Give the readers a moment to drain, then finish anyway so the app never waits on it.
            var drained = Task.WhenAll(output, error);
            if (await Task.WhenAny(drained, Task.Delay(DrainTimeout)) == drained) await drained;
        }
        catch (Exception ex) { ProcessError = ex.Message; }
        var code = child.HasExited ? child.ExitCode : -1;

        stopDelay?.Cancel();
        stopDelay?.Dispose();
        stopDelay = null;
        stopFile?.Dispose();
        stopFile = null;
        child.Dispose();
        process = null;
        CanForceQuit = false;
        Running = false;
        OnExited(code);
        return code;
    }

    private static async Task ReadAsync(StreamReader stream, Action<string> receive)
    {
        while (await stream.ReadLineAsync() is { } line) receive(line);
    }

    protected virtual void ReadStdout(string line) { }
    protected virtual void ReadStderr(string line) { }
    protected virtual Task ReadStderrAsync(StreamReader stderr) => ReadAsync(stderr, ReadStderr);
    protected virtual void OnExited(int code) { }

    protected bool Connected => process is not null;

    protected void Send(object value) => SendLine(JsonSerializer.Serialize(value, Engine.Json));
    private void SendLine(string json)
    {
        var input = process?.StandardInput ?? throw new EngineError("The helper isn't connected.");
        input.WriteLine(json);
        input.Flush();
    }

    public void Interrupt()
    {
        if (process is not { HasExited: false } child || stopFile is null || StopRequested) return;
        try
        {
            stopFile.Request();
            StopRequested = true;
            stopDelay = new CancellationTokenSource();
            _ = WaitToOfferForceQuitAsync(child, stopDelay.Token);
        }
        catch (IOException ex) { ProcessError = ex.Message; }
        catch (UnauthorizedAccessException ex) { ProcessError = ex.Message; }
    }

    private async Task WaitToOfferForceQuitAsync(Process child, CancellationToken token)
    {
        try
        {
            await Task.Delay(StopFile.GracePeriod, token);
            if (ReferenceEquals(process, child) && !child.HasExited) CanForceQuit = true;
        }
        catch (OperationCanceledException) { }
    }

    public void ForceQuit()
    {
        if (!CanForceQuit || process is not { HasExited: false } child) return;
        try { child.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) when (child.HasExited) { }
        catch (System.ComponentModel.Win32Exception ex) { ProcessError = ex.Message; }
    }
}
