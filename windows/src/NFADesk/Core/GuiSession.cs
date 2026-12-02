using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NFADesk.Core;

public sealed record PromptChoice(string Title, string? Disabled, bool Checked);

public sealed record BridgePrompt(int Id, BridgePrompt.PromptKind Kind, string Message, string? Error,
    PromptChoice[] Choices, int? DefaultIndex, bool DefaultBool, string DefaultText, bool Directories,
    bool Secret, bool Deliberate)
{
    public enum PromptKind { Select, Checkbox, Confirm, Text, Path, Autocomplete, Input, Pause }
    public DateTimeOffset Shown { get; } = DateTimeOffset.UtcNow;
    public bool Armed => DateTimeOffset.UtcNow - Shown > TimeSpan.FromSeconds(1);
}

public sealed record BridgeEvent
{
    public required string T { get; init; }
    public string? Ansi { get; init; }
    public string? Text { get; init; }
    public int? Id { get; init; }
    public string? Kind { get; init; }
    public string? Message { get; init; }
    public string? Error { get; init; }
    public PromptChoice[]? Choices { get; init; }
    public int? DefaultIndex { get; init; }
    public bool? DefaultBool { get; init; }
    public string? DefaultText { get; init; }
    public bool? Dirs { get; init; }
    public bool? Secret { get; init; }
    public bool? Deliberate { get; init; }
    public string? Name { get; init; }
    public string? Serial { get; init; }
    public string? Caliber { get; init; }
    public string? Label { get; init; }
    public bool? Ok { get; init; }
    public string? Want { get; init; }
    public string? Got { get; init; }
    public string? Number { get; init; }

    [JsonIgnore]
    public BridgePrompt? Prompt
    {
        get
        {
            if (T != "ask" || Id is not { } id || !Enum.TryParse<BridgePrompt.PromptKind>(Kind, true, out var kind) ||
                Kind != kind.ToString().ToLowerInvariant()) return null;
            return new BridgePrompt(id, kind, Message ?? "", Error, Choices ?? [], DefaultIndex,
                DefaultBool ?? true, DefaultText ?? "", Dirs ?? false, Secret ?? false, Deliberate ?? false);
        }
    }
}

public sealed partial class GuiSession : HelperSession
{
    private readonly AnsiRenderer renderer = new();

    [ObservableProperty] private IReadOnlyList<LogLine> lines = [];
    [ObservableProperty] private string? status;
    [ObservableProperty] private BridgePrompt? prompt;
    [ObservableProperty] private FilingState? filing;

    public event Action<int>? Exited;
    public event Action? AttentionRequested;
    public string Transcript => string.Join('\n', renderer.AllLines.Select(line => line.Text));

    public void Start(string python, string bridge, string workspace, string action,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        if (Connected) return;
        renderer.Clear();
        Lines = [];
        Status = null;
        Prompt = null;
        Filing = null;
        var info = Platform.Command(python, workspace, bridge, workspace, action);
        if (environment is not null)
            foreach (var (key, value) in environment) info.Environment[key] = value;
        if (!info.Environment.ContainsKey("EFORMS_GUI_COLUMNS")) info.Environment["EFORMS_GUI_COLUMNS"] = "120";
        info.Environment.Remove("TERM");
        _ = Launch(info);
    }

    public void Answer(object? value)
    {
        if (StopRequested || Prompt is not { Armed: true, Secret: false } current) return;
        Reply(new { current.Id, Value = value });
    }

    public void Cancel()
    {
        if (Prompt is { } current && !StopRequested) Reply(new { current.Id, Cancel = true });
    }

    private void Reply(object reply)
    {
        if (!Connected) return;
        try
        {
            Send(reply);
            Prompt = null;
        }
        catch (Exception ex) { Append($"\nCouldn't send the answer: {ex.Message}\n"); }
    }

    protected override void ReadStdout(string line)
    {
        BridgeEvent? e;
        try { e = JsonSerializer.Deserialize<BridgeEvent>(line, Engine.Json); }
        catch (JsonException) { return; }
        if (e is null) return;
        switch (e.T)
        {
            case "out": Append(e.Ansi ?? ""); break;
            case "status": Status = e.Text; break;
            case "clear": renderer.Clear(); Lines = []; Filing = null; break;
            case "filing":
                Filing ??= new FilingState();
                Filing.Apply(e);
                OnPropertyChanged(nameof(Filing));
                break;
            case "bell": AttentionRequested?.Invoke(); break;
            case "ask":
                Prompt = e.Prompt;
                if (Prompt is { Secret: true })
                {
                    Cancel();
                    Append("\nEnter passwords directly in the browser.\n");
                }
                if (Prompt is not null) AttentionRequested?.Invoke();
                break;
        }
    }

    protected override async Task ReadStderrAsync(StreamReader stderr)
    {
        var buffer = new char[4096];
        int read;
        while ((read = await stderr.ReadAsync(buffer)) != 0)
            Append(new string(buffer, 0, read));
    }

    private void Append(string value)
    {
        renderer.Feed(value);
        Lines = renderer.AllLines;
        OnPropertyChanged(nameof(Transcript));
    }

    protected override void OnExited(int code)
    {
        Prompt = null;
        Status = null;
        Filing?.End();
        OnPropertyChanged(nameof(Filing));
        Append($"\n\x1b[2mSession ended{(code == 0 ? "" : $" (exit {code})")}. Choose a workflow above to continue.\x1b[0m\n");
        Exited?.Invoke(code);
    }
}
