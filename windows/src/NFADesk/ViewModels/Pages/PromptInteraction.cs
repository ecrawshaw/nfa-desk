using NFADesk.Core;

namespace NFADesk.ViewModels.Pages;

public static class PromptInteraction
{
    public static int InitialChoice(BridgePrompt prompt) =>
        prompt.DefaultIndex is int index && index >= 0 && index < prompt.Choices.Length
            ? index : Math.Max(0, Array.FindIndex(prompt.Choices, choice => choice.Disabled is null));

    public static bool CanChoose(BridgePrompt prompt, int index) =>
        index >= 0 && index < prompt.Choices.Length && prompt.Choices[index].Disabled is null;

    public static int MoveChoice(BridgePrompt prompt, int index, int step)
    {
        for (var offset = 1; offset <= prompt.Choices.Length; offset++)
        {
            var next = (index + step * offset + prompt.Choices.Length) % prompt.Choices.Length;
            if (CanChoose(prompt, next)) return next;
        }
        return index;
    }

    public static bool IsDefault(BridgePrompt prompt, bool value) =>
        !prompt.Deliberate && prompt.DefaultBool == value;

    public static string[] Suggestions(BridgePrompt prompt, string text)
    {
        var query = text.Trim();
        if (prompt.Kind != BridgePrompt.PromptKind.Autocomplete || query.Length == 0) return [];
        var hits = prompt.Choices.Select(choice => choice.Title)
            .Where(title => title.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        return hits.Length == 1 && string.Equals(hits[0], query, StringComparison.CurrentCultureIgnoreCase)
            ? [] : hits.Take(8).ToArray();
    }

    public static int[] CheckedChoices(BridgePrompt prompt) =>
        Enumerable.Range(0, prompt.Choices.Length).Where(index => prompt.Choices[index].Checked).ToArray();
}
