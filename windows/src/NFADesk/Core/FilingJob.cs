using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NFADesk.Core;

public sealed record FilingResult(FilingResult.Item[] Items, FilingResult.Packet[] Packets, int CleoLater)
{
    public sealed record Item(string Serial, string Status, string ApplicationNumber,
        [property: JsonPropertyName("submitted")] bool? SubmittedValue = null)
    {
        [JsonIgnore] public bool Submitted => SubmittedValue == true;
        public string Id => Serial;
    }

    public sealed record Packet(int Person, string Path, string[] Missing);
}

public sealed record FilingMessage
{
    public required string T { get; init; }
    public string? Name { get; init; }
    public string? Serial { get; init; }
    public int? People { get; init; }
    public int? Id { get; init; }
    public string? Kind { get; init; }
    public string? Text { get; init; }
    public string? Message { get; init; }
    public string? Caliber { get; init; }
    public string? Label { get; init; }
    public string? Want { get; init; }
    public string? Got { get; init; }
    public bool? Ok { get; init; }
    public string? Number { get; init; }
    public FilingResult.Item[]? Items { get; init; }
    public FilingResult.Packet[]? Packets { get; init; }
    public int? CleoLater { get; init; }

    public bool IsBrowserFinish => Kind == "continue" &&
        Text?.Contains("log out and close the browser", StringComparison.OrdinalIgnoreCase) == true;

    public static FilingMessage Parse(string line) =>
        JsonSerializer.Deserialize<FilingMessage>(line, Engine.Json) ?? throw new JsonException("Missing filing response.");
}

public sealed record ApprovalsReport(int Total, int Suppressors, string OtherNfa, int Unreadable,
    ApprovalsReport.Approved[] Matched, ApprovalsReport.Approved[] Differs, ApprovalsReport.Approved[] Unknown,
    ApprovalsReport.Rejected[] Disapproved, string[] MarkedDisapproved, string[] Correction, string[] Unsure,
    string[] PendingSubmitted, string[] RecordedFiled, string[] Waiting, int Updated, int Added, int NewNfa,
    int Misread, int SentToServer, string[] Alerts)
{
    public sealed record Approved(string Serial, string Caliber, string OverallLength, string ApprovedDate, string[] Notes)
    {
        [JsonPropertyName("approved")]
        public string ApprovedDate { get; init; } = ApprovedDate;
        public string Id => Serial + ApprovedDate;
    }

    public sealed record Rejected(string Serial, string Caliber, string Filed, string Status)
    {
        public string Id => Serial;
    }
}

public sealed partial class FilingJob(string? logDirectory = null, Platform? platform = null) : HelperSession
{
    public sealed record ActivityEntry(int Id, DateTimeOffset Date, FilingMessage Message);

    private readonly List<string> stampedSerials = [];
    private readonly List<FilingMessage> events = [];
    private readonly List<ActivityEntry> activity = [];
    private readonly List<string> details = [];
    private RunLog? runLog;

    [ObservableProperty] private string phase = "";
    [ObservableProperty] private FilingMessage? question;
    [ObservableProperty] private FilingResult? result;
    [ObservableProperty] private string? error;
    [ObservableProperty] private FilingState progress = new();
    [ObservableProperty] private ApprovalsReport? approvals;
    [ObservableProperty] private string? logPath;
    [ObservableProperty] private string? logError;

    public IReadOnlyList<string> StampedSerials => stampedSerials;
    public IReadOnlyList<FilingMessage> Events => events;
    public IReadOnlyList<ActivityEntry> Activity => activity;
    public IReadOnlyList<string> Details => details;
    public event Action? AttentionRequested;

    public string? SubmittedNumber(string serial)
    {
        var number = Progress.Groups.LastOrDefault(group => group.Serial == serial)?.Number;
        if (!string.IsNullOrEmpty(number)) return number;
        var item = Result?.Items.FirstOrDefault(item => item.Serial == serial);
        return item is { Submitted: true } && !string.IsNullOrEmpty(item.ApplicationNumber) ? item.ApplicationNumber : null;
    }

    public void Start(string workspace, IReadOnlyDictionary<string, object?> job)
    {
        if (Connected || Running) return;
        Phase = "";
        stampedSerials.Clear();
        events.Clear();
        activity.Clear();
        details.Clear();
        OnPropertyChanged(nameof(StampedSerials));
        OnPropertyChanged(nameof(Events));
        OnPropertyChanged(nameof(Activity));
        OnPropertyChanged(nameof(Details));
        Question = null;
        Result = null;
        Error = null;
        Progress = new FilingState();
        Approvals = null;
        LogPath = LogError = null;

        var script = Platform.Resource("filing");
        if (!File.Exists(script))
        {
            Error = "The app's filing script is missing. Rebuild the app.";
            return;
        }

        try
        {
            runLog = new RunLog(job.GetValueOrDefault("job") as string ?? "file", logDirectory ?? platform?.RunLogs);
            LogPath = runLog.Path;
        }
        catch (Exception ex) { ReportLogError(ex); }

        try
        {
            var info = Platform.Command((platform ?? Platform.Current).Python(workspace), workspace, script, workspace);
            _ = Launch(info, JsonSerializer.Serialize(job, Engine.Json));
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            CloseLog();
        }
    }

    public void Answer(int id, string value)
    {
        if (!Connected || StopRequested || Question is not { } pending || pending.Id != id) return;
        try
        {
            Send(new { Id = id, Value = value });
            try { runLog?.Answer(id, pending.Kind, value); }
            catch (Exception ex) { ReportLogError(ex); }
            Question = null;
        }
        catch (Exception ex) { Error = ex.Message; }
    }

    protected override void ReadStdout(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        var date = DateTimeOffset.Now;
        try { runLog?.Stdout(line, date); }
        catch (Exception ex) { ReportLogError(ex); }
        try { Receive(line, date); }
        catch (JsonException ex) { Error = $"Invalid filing response: {ex.Message}"; }
    }

    protected override void ReadStderr(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        try { runLog?.Stderr(line); }
        catch (Exception ex) { ReportLogError(ex); }
        details.Add(line);
        if (details.Count > 200) details.RemoveAt(0);
        OnPropertyChanged(nameof(Details));
    }

    public void Receive(string line, DateTimeOffset? at = null) =>
        Receive(FilingMessage.Parse(line), line, at ?? DateTimeOffset.Now);

    /// <summary>Replays recorded protocol data without input, a helper, or a run log.</summary>
    public void Replay(IEnumerable<string> lines)
    {
        if (Connected) return;
        foreach (var line in lines)
        {
            try
            {
                var message = FilingMessage.Parse(line);
                if (message.T is "phase" or "stamped" or "event" or "question") Running = true;
                else if (message.T is "result" or "approvals" or "error") Running = false;
                Receive(message, line, DateTimeOffset.Now);
            }
            catch (JsonException ex) { Error = $"Invalid filing response: {ex.Message}"; }
        }
    }

    private void Receive(FilingMessage message, string line, DateTimeOffset date)
    {
        activity.Add(new ActivityEntry(activity.Count, date, message));
        OnPropertyChanged(nameof(Activity));
        switch (message.T)
        {
            case "phase": Phase = message.Name ?? ""; break;
            case "stamped" when message.Serial is { } serial:
                stampedSerials.Add(serial);
                OnPropertyChanged(nameof(StampedSerials));
                break;
            case "event":
                events.Add(message);
                OnPropertyChanged(nameof(Events));
                try
                {
                    if (JsonSerializer.Deserialize<BridgeEvent>(line, Engine.Json) is { } e) Progress.Apply(e);
                    OnPropertyChanged(nameof(Progress));
                }
                catch (JsonException) { }
                if (message.Kind == "banner" && Connected) AttentionRequested?.Invoke();
                break;
            case "question": Question = message; break;
            case "answered" when Question?.Id == message.Id: Question = null; break;
            case "approvals":
                try { Approvals = JsonSerializer.Deserialize<ApprovalsReport>(line, Engine.Json); }
                catch (JsonException) { Approvals = null; }
                break;
            case "result": Result = new FilingResult(message.Items ?? [], message.Packets ?? [], message.CleoLater ?? 0); break;
            case "error": Error = message.Message ?? "Filing stopped."; break;
        }
    }

    protected override void OnExited(int code)
    {
        CloseLog();
        Error ??= ProcessError;
        Finished(code);
    }

    public void Finished(int status)
    {
        if (Connected) return;
        Running = false;
        Question = null;
        if (Result is null && Approvals is null && Error is null)
            Error = $"The filing helper ended without a result (exit {status}). Check the activity log and the eForms dashboard before trying again.";
        if (status != 0 && Error is null)
            Error = $"The filing helper ended unexpectedly (exit {status}). Review your saved progress and the eForms dashboard before trying again.";
        Progress.Finish(status == 0 && Error is null && !StopRequested);
        OnPropertyChanged(nameof(Progress));
    }

    private void CloseLog()
    {
        try { runLog?.Dispose(); }
        catch (Exception ex) { ReportLogError(ex); }
        runLog = null;
    }

    private void ReportLogError(Exception ex) => LogError = $"The run log could not be saved: {ex.Message}";
}
