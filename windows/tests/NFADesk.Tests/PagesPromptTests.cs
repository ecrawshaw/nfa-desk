using NFADesk.Core;
using NFADesk.ViewModels.Pages;
using static NFADesk.Core.BridgePrompt.PromptKind;

namespace NFADesk.Tests;

public sealed class PagesPromptTests
{
    [Fact]
    public void SelectNavigationWrapsAndSkipsDisabledChoices()
    {
        var prompt = Make(Select, [new("Locked", "", false), new("One", null, false),
            new("Locked too", "Unavailable", false), new("Two", null, false)]);
        Assert.Equal(1, PromptInteraction.InitialChoice(prompt));
        Assert.Equal(3, PromptInteraction.InitialChoice(prompt with { DefaultIndex = 3 }));
        Assert.Equal(3, PromptInteraction.MoveChoice(prompt, 1, -1));
        Assert.Equal(1, PromptInteraction.MoveChoice(prompt, 3, 1));
        Assert.Equal(3, PromptInteraction.MoveChoice(prompt, 1, 1));
        Assert.False(PromptInteraction.CanChoose(prompt, 0));
        Assert.False(PromptInteraction.CanChoose(prompt, 4));
    }

    [Fact]
    public void EmptyAndFullyDisabledSelectPromptsDoNotMove()
    {
        var empty = Make(Select, []);
        Assert.Equal(0, PromptInteraction.MoveChoice(empty, 0, 1));
        var disabled = Make(Select, [new("Locked", "", false)]);
        Assert.Equal(0, PromptInteraction.MoveChoice(disabled, 0, -1));
        Assert.False(PromptInteraction.CanChoose(disabled, 0));
    }

    [Fact]
    public void ConfirmDefaultFollowsBridgeAndDeliberatePromptsHaveNone()
    {
        var prompt = Make(Confirm, []);
        Assert.True(PromptInteraction.IsDefault(prompt, true));
        Assert.False(PromptInteraction.IsDefault(prompt, false));
        Assert.True(PromptInteraction.IsDefault(prompt with { DefaultBool = false }, false));
        Assert.False(PromptInteraction.IsDefault(prompt with { Deliberate = true }, true));
        Assert.False(PromptInteraction.IsDefault(prompt with { Deliberate = true, DefaultBool = false }, false));
    }

    [Fact]
    public void AutocompleteTrimsAndIgnoresCaseAndLimitsMatchingSuggestions()
    {
        var prompt = Make(Autocomplete, Enumerable.Range(1, 12).Select(i => new PromptChoice($"Option {i}", null, false)).ToArray());
        Assert.Equal(8, PromptInteraction.Suggestions(prompt, "  option  ").Length);
        Assert.Equal(["Option 8"], PromptInteraction.Suggestions(prompt, "tion 8"));
        Assert.Empty(PromptInteraction.Suggestions(prompt, "OPTION 8"));
        Assert.Empty(PromptInteraction.Suggestions(prompt, " "));
        Assert.Empty(PromptInteraction.Suggestions(prompt with { Kind = Text }, "option"));
    }

    [Fact]
    public void CheckboxDefaultsPreserveTheBridgeSuppliedIndices()
    {
        var prompt = Make(Checkbox, [new("One", null, true), new("Two", null, false), new("Three", "Reason", true)]);
        Assert.Equal([0, 2], PromptInteraction.CheckedChoices(prompt));
    }

    private static BridgePrompt Make(BridgePrompt.PromptKind kind, PromptChoice[] choices) =>
        new(1, kind, "", null, choices, null, true, "", false, false, false);
}
