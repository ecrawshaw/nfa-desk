namespace NFADesk.Core;

public sealed record SettingsPayload(bool Exists, JSONValue Settings, bool Template, string ApplicantType, SettingsOptions Options);

public sealed record SettingsValidation
{
    public sealed record Document(string Key, string Level, string Detail);
    public string[] Errors { get; init; } = [];
    public Document[] Documents { get; init; } = [];
}

public sealed record SettingsOptions
{
    public sealed record Question(string Id, string Text);
    public string[] States { get; init; } = [];
    public string[] Races { get; init; } = [];
    public string[] Suffixes { get; init; } = [];
    public string[] Sexes { get; init; } = [];
    public Question[] Questions { get; init; } = [];
    public string DefaultDescription { get; init; } = "";
    public int DescriptionMax { get; init; } = 100;
    public string GeneratorUrl { get; init; } = "";
    public string Disclaimer { get; init; } = "";
}

public static class SettingsTemplate
{
    public static JSONValue Apply(JSONValue settings, IReadOnlyDictionary<string, JSONValue> answers,
        bool exists, int person = 0, bool replacing = true)
    {
        foreach (var (path, value) in answers)
        {
            var destination = person == 0 ? path : $"responsible_persons.{person}.{path}";
            if (replacing || string.IsNullOrEmpty(settings.At(destination)?.Text) ||
                (!exists && destination == "firearm.model"))
                settings = settings.Set(destination, value);
        }
        return settings;
    }
}
