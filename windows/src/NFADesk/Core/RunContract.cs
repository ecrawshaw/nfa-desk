namespace NFADesk.Core;

public enum RunKind { File, Practice, Approvals, CleoPackets }

public static class RunKinds
{
    public static string Title(this RunKind kind) => kind switch
    {
        RunKind.File => "Filing run",
        RunKind.Practice => "Practice run",
        RunKind.Approvals => "Check approvals",
        RunKind.CleoPackets => "CLEO packets",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static bool Submits(this RunKind kind) => kind == RunKind.File;
}

public sealed class ActiveRun(RunKind kind, IReadOnlyList<string> serials,
    IReadOnlyDictionary<string, string>? baseline = null, FilingJob? job = null)
{
    public Guid Id { get; } = Guid.NewGuid();
    public RunKind Kind { get; } = kind;
    public IReadOnlyList<string> Serials { get; } = serials.ToArray();
    public IReadOnlyDictionary<string, string> Baseline { get; } = baseline is null
        ? new Dictionary<string, string>() : new Dictionary<string, string>(baseline);
    public DateTimeOffset Started { get; } = DateTimeOffset.Now;
    public FilingJob Job { get; } = job ?? new FilingJob();
}
