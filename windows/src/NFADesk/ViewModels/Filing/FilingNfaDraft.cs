namespace NFADesk.ViewModels;

public sealed class FilingNfaDraft
{
    public sealed record Check(Dictionary<string, string> Errors, string ServerProblem);

    private static readonly string[] Required =
        ["serial_number", "mfr_name", "mfr_address", "model", "caliber", "barrel_length", "overall_length"];

    public static IReadOnlyList<string> Kinds { get; } =
        ["SHORT BARRELED RIFLE", "SHORT BARRELED SHOTGUN", "ANY OTHER WEAPON"];

    private readonly Dictionary<string, string> fields = new()
    {
        ["type"] = Kinds[0], ["mfr_country"] = "UNITED STATES"
    };

    public string this[string key]
    {
        get => fields.GetValueOrDefault(key, "");
        set => fields[key] = value;
    }

    public string Unit => this["type"] == Kinds[1] ? "Gauge" : "Caliber";
    public bool Filled => Required.All(key => !string.IsNullOrWhiteSpace(this[key]));
    public Dictionary<string, string> Parameters() => new(fields);

    public Dictionary<string, string> VisibleErrors(Check? check) => check?.Errors
        .Where(error => error.Key is "type" or "other" || this[error.Key].Length > 0)
        .ToDictionary() ?? [];

    public bool CanAdd(FilingPreview<Check> preview, bool saving) =>
        Filled && !saving && preview.IsCurrent &&
        preview.Value is { ServerProblem.Length: 0 } && VisibleErrors(preview.Value).Count == 0;
}
