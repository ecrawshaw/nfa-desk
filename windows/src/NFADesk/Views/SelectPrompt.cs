using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using NFADesk.Core;
using NFADesk.ViewModels.Pages;

namespace NFADesk.Views;

public sealed class SelectPrompt : UserControl
{
    private readonly BridgePrompt prompt;
    private readonly GuiSession session;
    private readonly Button[] rows;
    private readonly TextBlock[] enterMarkers;
    private static IBrush HighlightBrush => ViewParts.ThemeBrush("SystemFillColorAttentionBackgroundBrush");
    private int highlight;

    public SelectPrompt(BridgePrompt prompt, GuiSession session)
    {
        this.prompt = prompt;
        this.session = session;
        highlight = PromptInteraction.InitialChoice(prompt);
        rows = new Button[prompt.Choices.Length];
        enterMarkers = new TextBlock[rows.Length];
        var list = new StackPanel { Spacing = 3 };
        for (var i = 0; i < rows.Length; i++)
        {
            var index = i;
            var choice = prompt.Choices[index];
            var marker = LibraryParts.Secondary("↵", 12);
            marker.Width = 16;
            enterMarkers[index] = marker;
            var number = LibraryParts.Secondary(index < 9 ? (index + 1).ToString() : " ", 11);
            number.Width = 16;
            var label = ViewParts.Text(choice.Title);
            var detail = ViewParts.Row(LibraryParts.Secondary(choice.Disabled ?? "", 12), marker);
            var display = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
            Grid.SetColumn(label, 1);
            Grid.SetColumn(detail, 2);
            display.Children.AddRange([number, label, detail]);
            var row = new Button
            {
                Content = display, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 7),
                IsEnabled = choice.Disabled is null, IsTabStop = false
            };
            AutomationProperties.SetName(row, choice.Title);
            row.Click += (_, _) => Choose(index);
            row.PointerEntered += (_, _) =>
            {
                if (PromptInteraction.CanChoose(prompt, index)) Highlight(index, scroll: false);
            };
            rows[index] = row;
            list.Children.Add(row);
        }
        Content = new ScrollViewer { Content = list, MaxHeight = Math.Min(rows.Length * 38 + 8, 440) };
        Focusable = true;
        PaintHighlight();
        AddHandler(KeyDownEvent, HandleKey, RoutingStrategies.Tunnel);
    }

    internal void FocusChoice()
    {
        Focus();
        if (rows.Length > 0) rows[highlight].BringIntoView();
    }

    private void HandleKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return;
        switch (e.Key)
        {
            case Key.Up: Highlight(PromptInteraction.MoveChoice(prompt, highlight, -1), scroll: true); break;
            case Key.Down: Highlight(PromptInteraction.MoveChoice(prompt, highlight, 1), scroll: true); break;
            case Key.Enter: Choose(highlight); break;
            case >= Key.D1 and <= Key.D9: Choose(e.Key - Key.D1); break;
            case >= Key.NumPad1 and <= Key.NumPad9: Choose(e.Key - Key.NumPad1); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Choose(int index)
    {
        if (PromptInteraction.CanChoose(prompt, index)) PromptCard.Answer(prompt, session, index);
    }

    private void Highlight(int index, bool scroll)
    {
        if (index == highlight || rows.Length == 0) return;
        rows[highlight].Background = Brushes.Transparent;
        enterMarkers[highlight].IsVisible = false;
        highlight = index;
        rows[highlight].Background = HighlightBrush;
        enterMarkers[highlight].IsVisible = rows[highlight].IsEnabled;
        if (scroll) rows[index].BringIntoView();
    }

    private void PaintHighlight()
    {
        for (var i = 0; i < rows.Length; i++)
        {
            rows[i].Background = i == highlight ? HighlightBrush : Brushes.Transparent;
            enterMarkers[i].IsVisible = i == highlight && rows[i].IsEnabled;
        }
    }
}
