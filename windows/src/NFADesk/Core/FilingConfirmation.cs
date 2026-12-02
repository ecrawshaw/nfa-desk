namespace NFADesk.Core;

public static class FilingConfirmation
{
    public static TimeSpan ReviewDelay { get; } = TimeSpan.FromSeconds(1);

    public static bool CanConfirm(FilePlan? plan, bool armed, bool loading, bool running,
        bool hasWorkspace, bool hasActiveRun, bool force, bool acknowledged) =>
        armed && !loading && !running && hasWorkspace && !hasActiveRun &&
        plan is { Problems.Length: 0, Items.Length: > 0 } && (!force || acknowledged);
}
