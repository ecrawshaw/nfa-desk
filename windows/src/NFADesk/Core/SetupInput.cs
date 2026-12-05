using System.Globalization;

namespace NFADesk.Core;

internal static class SetupInput
{
    private const string StateCodes =
        "AL AK AZ AR CA CO CT DE DC FL GA HI ID IL IN IA KS KY LA ME MD MA MI MN MS MO MT NE NV NH NJ NM NY NC ND OH OK OR PA RI SC SD TN TX UT VT VA WA WV WI WY";
    private const string Names =
        "Alabama|Alaska|Arizona|Arkansas|California|Colorado|Connecticut|Delaware|District of Columbia|Florida|Georgia|Hawaii|" +
        "Idaho|Illinois|Indiana|Iowa|Kansas|Kentucky|Louisiana|Maine|Maryland|Massachusetts|Michigan|Minnesota|Mississippi|" +
        "Missouri|Montana|Nebraska|Nevada|New Hampshire|New Jersey|New Mexico|New York|North Carolina|North Dakota|Ohio|" +
        "Oklahoma|Oregon|Pennsylvania|Rhode Island|South Carolina|South Dakota|Tennessee|Texas|Utah|Vermont|Virginia|" +
        "Washington|West Virginia|Wisconsin|Wyoming";

    private static readonly Dictionary<string, string> StateNames = StateCodes.Split(' ').Zip(Names.Split('|'))
        .ToDictionary(state => state.First, state => state.Second, StringComparer.OrdinalIgnoreCase);

    public static string Date(string value, int currentYear)
    {
        var parts = value.Trim().Split(['/', '-'], StringSplitOptions.TrimEntries);
        if (parts.Length != 3 || parts.Any(part => part.Length == 0 || !part.All(char.IsAsciiDigit)))
            return value;

        var iso = parts[0].Length == 4;
        var (monthText, dayText, yearText) = iso ? (parts[1], parts[2], parts[0]) : (parts[0], parts[1], parts[2]);
        if (monthText.Length > 2 || dayText.Length > 2 || yearText.Length is not (2 or 4)) return value;
        var year = int.Parse(yearText, CultureInfo.InvariantCulture);
        if (yearText.Length == 2) year += year <= currentYear % 100 ? 2000 : 1900;
        var month = int.Parse(monthText, CultureInfo.InvariantCulture);
        var day = int.Parse(dayText, CultureInfo.InvariantCulture);
        if (year == 0 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return value;
        return new DateOnly(year, month, day).ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);
    }

    public static string State(string value)
    {
        var state = value.Trim();
        if (StateNames.ContainsKey(state)) return state.ToUpperInvariant();
        foreach (var (code, name) in StateNames)
            if (state.Equals(name, StringComparison.OrdinalIgnoreCase)) return code;
        return value;
    }

    // The helper's settings and validation use full names.
    public static string StateName(string value) => StateNames.GetValueOrDefault(State(value), value);

    public static string Zip(string value)
    {
        var compact = string.Concat(value.Where(character => !char.IsWhiteSpace(character)));
        return compact.Length switch
        {
            5 when compact.All(char.IsAsciiDigit) => compact,
            9 when compact.All(char.IsAsciiDigit) => compact.Insert(5, "-"),
            10 when compact[5] == '-' && compact.Remove(5, 1).All(char.IsAsciiDigit) => compact,
            _ => value
        };
    }
}
