using NFADesk.Core;

namespace NFADesk.ViewModels;

public sealed class BrowserJobSelection
{
    public BrowserJobSelection(BrowserJobMode mode, IReadOnlyList<InventoryItem> items, IReadOnlyList<string> preselected)
    {
        Mode = mode;
        UpdateItems(items);
        var first = preselected.FirstOrDefault();
        PracticeSerial = Queued.FirstOrDefault(item => item.Serial == first)?.Serial ?? Queued.FirstOrDefault()?.Serial ?? "";
        Picked = Filed.Where(item => preselected.Count == 0 || preselected.Contains(item.Serial))
            .Select(item => item.Serial).ToHashSet(StringComparer.Ordinal);
    }

    public BrowserJobMode Mode { get; }
    public IReadOnlyList<InventoryItem> Queued { get; private set; } = [];
    public IReadOnlyList<InventoryItem> Filed { get; private set; } = [];
    public string PracticeSerial { get; set; }
    public HashSet<string> Picked { get; }
    public bool Fetch { get; set; } = true;
    public string StartLabel => Mode == BrowserJobMode.CleoPackets && !Fetch ? "Make the packets" : "Open the browser";

    public void UpdateItems(IReadOnlyList<InventoryItem> items)
    {
        Queued = items.Where(item => item.Status is "" or "queued").ToArray();
        Filed = items.Where(item => item.IsWaiting).ToArray();
    }

    public Request? Prepare(bool armed, bool running, bool hasWorkspace, bool hasActiveRun)
    {
        if (!armed || running || !hasWorkspace || hasActiveRun) return null;

        switch (Mode)
        {
            case BrowserJobMode.Practice when PracticeSerial.Length > 0 && Queued.Any(item => item.Serial == PracticeSerial):
                return new(RunKind.Practice, [PracticeSerial], new Dictionary<string, object?>
                {
                    ["serial"] = PracticeSerial,
                    ["confirmed"] = true
                });
            case BrowserJobMode.Approvals:
                return new(RunKind.Approvals, [], new Dictionary<string, object?> { ["confirmed"] = true });
            case BrowserJobMode.CleoPackets:
                var serials = Filed.Where(item => Picked.Contains(item.Serial)).Select(item => item.Serial).ToArray();
                return serials.Length == 0 ? null : new(RunKind.CleoPackets, serials, new Dictionary<string, object?>
                {
                    ["serials"] = serials,
                    ["fetch"] = Fetch
                });
            default:
                return null;
        }
    }

    public sealed record Request(RunKind Kind, IReadOnlyList<string> Serials, IReadOnlyDictionary<string, object?> Payload);
}
