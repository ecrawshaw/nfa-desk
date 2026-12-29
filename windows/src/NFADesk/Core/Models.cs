using System.Globalization;
using System.Text.RegularExpressions;

namespace NFADesk.Core;

public sealed record InventoryItem(string Id, string Serial, string Kind, string Caliber, string Length,
    string Status, string Filed, string Approved, string Application, string Eform, string Conditions,
    string Design, bool Built, string Pdf, string Model = "", bool Manual = false)
{
    public string Title => Capitalized(Status);
    public bool IsWaiting => Status is "filed" or "pending";
    public bool Matches(string query) => query.Length == 0 ||
        new[] { Serial, Kind, Caliber, Design, Status }.Any(field => field.Contains(query, StringComparison.CurrentCultureIgnoreCase));

    public static string Masked(string value)
    {
        var elements = StringInfo.ParseCombiningCharacters(value);
        return elements.Length > 4 ? "…" + value[elements[^4]..] : value;
    }

    public string PipelineStatus => Status switch
    {
        "" or "queued" => "Queued",
        "filed" => "Pending",
        "approved" => Built ? "Built" : "Approved",
        _ => "Needs attention"
    };

    public string DisplayModel => string.IsNullOrWhiteSpace(Model) ? "N/A" : Model.Trim();
    public double? NumericLength => double.TryParse(Length, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
    private static DateTime? ParseDate(string value)
    {
        if (DateTimeOffset.TryParseExact(value, ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"],
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var timestamp))
            return timestamp.LocalDateTime;
        return DateTime.TryParseExact(value, ["yyyy-MM-dd", "MM/dd/yyyy", "MMM d, yyyy", "yyyy-MM-dd HH:mm:ss"],
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
    }
    public DateTime? FiledSortDate => ParseDate(Filed);
    public DateTime? ApprovedSortDate => ParseDate(Approved);
    public int? FilingAge => FiledSortDate is DateTime date ? Math.Max(0, (DateTime.Today - date.Date).Days) : null;

    private static string Capitalized(string value) => Regex.Replace(value.ToLowerInvariant(),
        @"\b\p{L}", match => match.Value.ToUpperInvariant());
}

public sealed record Snapshot
{
    public InventoryItem[] Items { get; init; } = [];
    public bool Remote { get; init; }
    public string Seen { get; init; } = "";
    public bool Configured { get; init; }
}

public enum Section { Inventory, Approvals, CleoPackets, Presets, Documents }
public enum Workflow { Menu, Settings, Add, Approvals, Practice, Check, Export, Backup, Install, File, Resolve }

public static class NavigationLabels
{
    public static string Title(this Section section) => section == Section.CleoPackets ? "CLEO packets" : section.ToString();
    public static string Title(this Workflow workflow) => workflow switch
    {
        Workflow.Menu => "eForms menu",
        Workflow.Settings => "Settings",
        Workflow.Add => "Add an item",
        Workflow.Approvals => "Check approvals",
        Workflow.Practice => "Practice run",
        Workflow.Check => "Check setup",
        Workflow.Export => "Export inventory",
        Workflow.Backup => "Back up records",
        Workflow.Install => "Install dependencies",
        Workflow.File => "File queued items",
        Workflow.Resolve => "Resolve a pending row",
        _ => throw new ArgumentOutOfRangeException(nameof(workflow))
    };
}
