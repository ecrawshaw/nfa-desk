using NFADesk.Core;

namespace NFADesk.ViewModels;

public sealed class FilingReview(IReadOnlyList<string> serials, bool force,
    Func<IReadOnlyList<string>, bool, Task<FilePlan>> fetch, Func<TimeSpan, Task>? delay = null)
{
    private int revision;
    private string[] requestedSerials = serials.ToArray();

    public bool Force { get; } = force;
    public FilePlan? Plan { get; private set; }
    public int Count => Plan?.Items.Length ?? requestedSerials.Length;
    public bool Loading { get; private set; } = true;
    public bool Armed { get; private set; }
    public string? Error { get; private set; }
    public event Action? Changed;

    public static IReadOnlyList<string> InitialSerials(IReadOnlyList<string> preselected, Snapshot snapshot) =>
        preselected.Count != 0 ? preselected : snapshot.Items
            .Where(item => item.Status is "" or "queued").Select(item => item.Serial).ToArray();

    public bool CanConfirm(bool running, bool hasWorkspace, bool hasActiveRun, bool acknowledged) =>
        FilingConfirmation.CanConfirm(Plan, Armed, Loading, running, hasWorkspace, hasActiveRun, Force, acknowledged);

    public async Task LoadAsync()
    {
        var current = ++revision;
        Plan = null;
        Loading = true;
        Armed = false;
        Error = null;
        Changed?.Invoke();

        FilePlan plan;
        try { plan = await fetch(requestedSerials, Force); }
        catch (Exception ex)
        {
            if (current != revision) return;
            Error = ex.Message;
            Loading = false;
            Changed?.Invoke();
            return;
        }

        if (current != revision) return;
        Plan = plan;
        requestedSerials = plan.Items.Select(item => item.Serial).ToArray();
        Loading = false;
        Changed?.Invoke();

        await (delay ?? Task.Delay)(FilingConfirmation.ReviewDelay);
        if (current != revision) return;
        Armed = true;
        Changed?.Invoke();
    }

    public Task RemoveAsync(string serial)
    {
        if (Loading || Plan is null) return Task.CompletedTask;
        requestedSerials = requestedSerials.Where(value => value != serial).ToArray();
        return LoadAsync();
    }

    public void Invalidate()
    {
        revision++;
        Plan = null;
        Loading = false;
        Armed = false;
        Changed?.Invoke();
    }
}
