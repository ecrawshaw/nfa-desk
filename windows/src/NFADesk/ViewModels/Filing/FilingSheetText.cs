using System.Globalization;

namespace NFADesk.ViewModels;

public static class FilingSheetText
{
    public static string AddedSerials(IReadOnlyList<string> serials) =>
        serials.Count == 1 ? $"Added {serials[0]}" : $"Added {serials[0]} – {serials[^1]} ({serials.Count})";

    public static string ApplicationNumber(string text) => new(text.Where(char.IsAsciiDigit).ToArray());

    public static string SignatureDate(DateTime date) => date.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);

    public static string Status(string status) => status switch
    {
        "" or "queued" => "Queued",
        "filed" => "Pending",
        "pending" => "Needs attention",
        _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(status.ToLowerInvariant())
    };
}
