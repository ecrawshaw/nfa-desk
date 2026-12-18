using System.Globalization;
using NFADesk.Core;

namespace NFADesk.ViewModels.Pages;

public sealed record DocumentCatalog(string Folder, DocumentCatalog.Document[] Files)
{
    public sealed record Document(string Path, string Name, string Relative, string Group, double Modified,
        string? Key = null, string[]? Serials = null)
    {
        public bool Mailed { get; set; }
    }
}

public sealed record LibraryPresetCatalog(LibraryPresetCatalog.Preset[] Presets, string[] Problems)
{
    public sealed record Preset(string Id, string Name, string Origin, SubmissionPreset.Variant[] Variants,
        string? Designer = null, string? Source = null, bool Shared = false);
}

public sealed record ApprovalGroups(
    InventoryItem[] ReadyToBuild, InventoryItem[] Built, InventoryItem[] Waiting, InventoryItem[] NewlyApproved)
{
    public static ApprovalGroups From(Snapshot snapshot, IReadOnlySet<string>? baseline)
    {
        var approved = snapshot.Items.Where(item => item.Status == "approved").ToArray();
        return new ApprovalGroups(
            approved.Where(item => !item.Built).ToArray(),
            approved.Where(item => item.Built).ToArray(),
            snapshot.Items.Where(item => item.Status == "filed").ToArray(),
            baseline is null ? [] : approved.Where(item => !baseline.Contains(item.Serial)).ToArray());
    }

    public string ResultTitle => NewlyApproved.Length switch
    {
        0 => "No new approvals",
        1 => "One new approval. A little closer.",
        2 => "Two new approvals. A little closer.",
        var count => $"{count} new approvals. A little closer."
    };

    public static string Subtitle(DateTimeOffset? checkedAt, string seen, string trustName)
    {
        var checkedText = checkedAt is { } date
            ? $"Last checked {date.ToLocalTime():MMM d, t}"
            : seen.Length > 0 ? $"Last checked {seen}" : "Not checked yet";
        return trustName.Length > 0 ? $"{checkedText} · {trustName}" : checkedText;
    }

    public static string DaysWaiting(string filed, DateOnly today)
    {
        if (!DateOnly.TryParseExact(filed, ["M/d/yyyy", "yyyy-MM-dd"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return "Date unavailable";
        var days = Math.Max(0, today.DayNumber - date.DayNumber);
        return $"{days} {(days == 1 ? "day" : "days")} waiting";
    }
}

public sealed class PacketSelection
{
    private readonly HashSet<string> picked = new(StringComparer.Ordinal);
    private string? workspace;

    public void UseWorkspace(string? path)
    {
        if (workspace == path) return;
        workspace = path;
        picked.Clear();
    }

    public bool Contains(string serial) => picked.Contains(serial);

    public void Set(string serial, bool selected)
    {
        if (selected) picked.Add(serial);
        else picked.Remove(serial);
    }

    public void SetAll(IEnumerable<InventoryItem> filed, bool selected)
    {
        picked.Clear();
        if (selected) picked.UnionWith(filed.Select(item => item.Serial));
    }

    public string[] Selected(IEnumerable<InventoryItem> filed) =>
        filed.Where(item => picked.Contains(item.Serial)).Select(item => item.Serial).ToArray();
}
