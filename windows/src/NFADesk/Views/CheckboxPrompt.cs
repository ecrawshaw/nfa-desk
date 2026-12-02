using Avalonia.Controls;
using Avalonia.Layout;
using NFADesk.Core;
using NFADesk.ViewModels.Pages;

namespace NFADesk.Views;

public sealed class CheckboxPrompt : UserControl
{
    public CheckboxPrompt(BridgePrompt prompt, GuiSession session)
    {
        var ticked = PromptInteraction.CheckedChoices(prompt).ToHashSet();
        var count = LibraryParts.Secondary("", 12);
        var choices = new StackPanel { Spacing = 4 };
        var checks = new CheckBox[prompt.Choices.Length];
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(LibraryParts.Across(ViewParts.Row(
            ViewParts.Button("Select all", () => SetAll(true)), ViewParts.Button("Select none", () => SetAll(false))), count));
        for (var i = 0; i < checks.Length; i++)
        {
            var index = i;
            var choice = prompt.Choices[i];
            var label = ViewParts.Row(ViewParts.Text(choice.Title));
            if (choice.Disabled is { } reason) label.Children.Add(LibraryParts.Secondary(reason, 12));
            var check = new CheckBox
            {
                Content = label, IsEnabled = choice.Disabled is null, IsChecked = ticked.Contains(i),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            check.IsCheckedChanged += (_, _) =>
            {
                if (check.IsChecked == true) ticked.Add(index);
                else ticked.Remove(index);
                RefreshCount();
            };
            checks[i] = check;
            choices.Children.Add(check);
        }
        body.Children.Add(new ScrollViewer { Content = choices, MaxHeight = Math.Min(checks.Length * 30 + 8, 300) });
        var proceed = ViewParts.Button("Continue", () => PromptCard.Answer(prompt, session, ticked.Order().ToArray()), true);
        proceed.IsDefault = true;
        body.Children.Add(PromptCard.ActionRow(proceed));
        RefreshCount();
        Content = body;

        void SetAll(bool selected)
        {
            foreach (var check in checks) check.IsChecked = selected && check.IsEnabled;
        }

        void RefreshCount() => count.Text = $"{ticked.Count} selected";
    }
}
