using NFADesk.Core;

namespace NFADesk.ViewModels;

public sealed class FilingPresetDraft
{
    public sealed record Pick(string Variant, int Count, string Caliber);
    public sealed record Request(string Preset, string Serial, string ModelMode, Pick[] Picks);

    private readonly Dictionary<string, Pick> picks = [];
    public SubmissionPreset? Preset { get; private set; }
    public bool HasInteracted { get; set; }

    public void Select(SubmissionPreset? preset)
    {
        Preset = preset;
        picks.Clear();
        foreach (var variant in preset?.Variants ?? [])
            picks[variant.Id] = new Pick(variant.Id, 0, variant.Calibers.FirstOrDefault()?.Value ?? "");
    }

    public void SetCount(string variant, int count)
    {
        HasInteracted = true;
        picks[variant] = picks[variant] with { Count = Math.Clamp(count, 0, 100) };
    }

    public void SetCaliber(string variant, string caliber)
    {
        HasInteracted = true;
        picks[variant] = picks[variant] with { Caliber = caliber };
    }

    public Request Parameters(string serial, string mode) =>
        new(Preset?.Id ?? "", serial, mode, Preset?.Variants.Select(variant => picks[variant.Id]).ToArray() ?? []);

    public bool IsInitialProblem(string problem) =>
        !HasInteracted && problem.StartsWith("Pick at least one model and how many", StringComparison.Ordinal);
}
