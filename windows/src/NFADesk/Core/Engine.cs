using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace NFADesk.Core;

public sealed class EngineError(string message) : Exception(message);

public sealed record SetupCheck(string Level, string Label, string Detail)
{
    public string Id => Label + Detail;
}

public sealed record EngineOverview(string Version, bool Configured, string[] Problems, bool Server);
public sealed record AddDefaults(string Serial, string Caliber, string Length);
public sealed record AddPreview(string[] Serials, string[] Problems);
public readonly record struct Ignored;
public sealed record PresetCatalog(SubmissionPreset[] Presets, string[] Problems);
public sealed record SubmissionPreset(string Id, string Name, SubmissionPreset.Variant[] Variants)
{
    public sealed record Variant(string Id, string Label, string Model, string OverallLength, Variant.Caliber[] Calibers)
    {
        public sealed record Caliber(string Value, string Label);
    }
}

public sealed record PresetPreview(PresetPreview.Row[] Rows, string[] Problems)
{
    public sealed record Row(string SerialNumber, string Caliber, string OverallLength, string Model)
    {
        public string Id => SerialNumber;
    }
}

public sealed record PresetAdded(string[] Added);
public sealed record FilePlan(FilePlan.Item[] Items, string[] Problems, bool Individual, string[] Others,
    string SsnQuestion, string CleoLine, string AnswersLine)
{
    public sealed record Item(string Serial, string Caliber, string OverallLength, string Model, string Type)
    {
        public string Id => Serial;
    }
}

public static class Engine
{
    public static JsonSerializerOptions Json { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true
    };

    public static async Task<T> CallAsync<T>(string method, string workspace, object? parameters = null, Platform? platform = null)
    {
        const string noAnswer = "The helper didn't answer. Check setup, or run Install / repair dependencies.";
        var script = Platform.Resource("engine");
        if (!File.Exists(script)) throw new EngineError("The app's engine script is missing. Rebuild the app.");

        var input = JsonSerializer.Serialize(parameters ?? new { }, Json);
        var (output, _, _) = await RunAsync((platform ?? Platform.Current).Python(workspace),
            workspace, input, script, workspace, method).ConfigureAwait(false);
        var line = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        if (line is null) throw new EngineError(noAnswer);
        using var result = JsonDocument.Parse(line);
        var envelope = result.RootElement;
        if (envelope.ValueKind != JsonValueKind.Object) throw new EngineError(noAnswer);
        if (!envelope.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True)
            throw new EngineError(envelope.TryGetProperty("error", out var error) ? error.GetString() ?? "Something went wrong" : "Something went wrong");
        if (typeof(T) == typeof(Ignored)) return (T)(object)new Ignored();
        return envelope.GetProperty("result").Deserialize<T>(Json)
            ?? throw new EngineError(noAnswer);
    }

    public static async Task<Snapshot> SnapshotAsync(string workspace, Platform? platform = null)
    {
        var script = Platform.Resource("snapshot");
        if (!File.Exists(script)) throw new EngineError("The app's inventory script is missing. Rebuild the app.");
        var (output, error, code) = await RunAsync((platform ?? Platform.Current).Python(workspace),
            workspace, null, script, workspace).ConfigureAwait(false);
        if (code != 0) throw new EngineError((error + output).Trim());
        return JsonSerializer.Deserialize<Snapshot>(output, Json) ?? throw new EngineError("The helper didn't return an inventory.");
    }

    internal static void Redirect(ProcessStartInfo info)
    {
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardInput = info.RedirectStandardOutput = info.RedirectStandardError = true;
        info.StandardInputEncoding = info.StandardOutputEncoding = info.StandardErrorEncoding = new UTF8Encoding(false);
        info.Environment["PYTHONIOENCODING"] = "utf-8";
        info.Environment["PYTHONUNBUFFERED"] = "1";
    }

    private static async Task<(string Output, string Error, int ExitCode)> RunAsync(
        string executable, string workspace, string? input, params string[] args)
    {
        var info = Platform.Command(executable, workspace, args);
        Redirect(info);
        using var stop = new StopFile();
        stop.Attach(info);
        using var process = Process.Start(info) ?? throw new EngineError("Couldn't start the helper.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            if (input is not null) await process.StandardInput.WriteAsync(input).ConfigureAwait(false);
        }
        finally { process.StandardInput.Close(); }
        await Task.WhenAll(output, error, process.WaitForExitAsync()).ConfigureAwait(false);
        return (await output, await error, process.ExitCode);
    }
}
