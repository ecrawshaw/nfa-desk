using Avalonia.Controls;
using NFADesk.Core;
using NFADesk.ViewModels.Pages;

namespace NFADesk.Views;

public sealed class ConfirmPrompt : UserControl
{
    public ConfirmPrompt(BridgePrompt prompt, GuiSession session)
    {
        var actions = PromptCard.ActionRow(Choice("No", false), Choice("Yes", true));
        Content = prompt.Deliberate
            ? LibraryParts.Across(LibraryParts.Secondary("Choose deliberately: this opens the browser or files again.", 12), actions)
            : actions;

        Button Choice(string title, bool value)
        {
            var isDefault = PromptInteraction.IsDefault(prompt, value);
            var button = ViewParts.Button(title, () => PromptCard.Answer(prompt, session, value), isDefault);
            button.MinWidth = 70;
            button.IsDefault = isDefault;
            return button;
        }
    }
}
