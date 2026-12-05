using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;

namespace NFADesk.Views;

internal static class ViewParts
{
    /// <summary>"1 item", "2 items".</summary>
    internal static string Count(int number, string noun) => $"{number:N0} {noun}{(number == 1 ? "" : "s")}";

    public static TextBlock Title(string? text) => TextOf(new TextBlock(), text, "title");
    public static TextBlock Subtitle(string? text) => TextOf(new TextBlock(), text, "subtitle");
    public static TextBlock BodyStrong(string? text) => TextOf(new TextBlock(), text, "body-strong");
    public static TextBlock Caption(string? text) => TextOf(new TextBlock(), text, "caption");
    public static TextBlock Text(string? text, double size = 14, bool strong = false) =>
        TextOf(new TextBlock(), text, TextStyle(size, strong));

    internal static string TextStyle(double size, bool strong) =>
        size >= 24 ? "title" : size >= 18 ? "subtitle" : size <= 12 ? "caption" : strong ? "body-strong" : "body";

    internal static IBrush ThemeBrush(string key) =>
        Application.Current!.TryGetResource(key, Application.Current.ActualThemeVariant, out var value) && value is IBrush brush
            ? brush : Brushes.Transparent;

    internal static IBrush ErrorBrush => ThemeBrush("SystemFillColorCriticalBrush");
    internal static IBrush WarningBrush => ThemeBrush("SystemFillColorCautionBrush");
    internal static IBrush SuccessBrush => ThemeBrush("SystemFillColorSuccessBrush");

    internal static void ApplyTone(TextBlock label, IBrush? brush)
    {
        label.Classes.Set("error-text", brush is not null && brush == ErrorBrush);
        label.Classes.Set("warning-text", brush is not null && brush == WarningBrush);
        label.Classes.Set("success-text", brush is not null && brush == SuccessBrush);
        if (!label.Classes.Contains("error-text") && !label.Classes.Contains("warning-text") && !label.Classes.Contains("success-text"))
            label.Foreground = brush;
        else
            label.ClearValue(TextBlock.ForegroundProperty);
    }

    internal static T TextOf<T>(T label, string? text, string style) where T : TextBlock
    {
        label.Text = text;
        label.TextWrapping = TextWrapping.Wrap;
        label.Classes.Add(style);
        return label;
    }

    public static Border Card(Control content, double padding = 16) => new()
    {
        Child = content, Classes = { "card" }, Padding = new Thickness(padding)
    };

    public static Border Chip(string? text, string? tone = null, bool status = false)
    {
        var chip = new Border { Child = Caption(text), Classes = { "chip" } };
        if (tone is not null) chip.Classes.Add(tone);
        if (status) chip.Classes.Add("status");
        return chip;
    }

    public static InfoBar Notice(InfoBarSeverity severity, string? message = null, string? title = null, Button? action = null) =>
        new() { Severity = severity, Title = title, Message = message, IsOpen = message is not null || title is not null,
            IsClosable = false, ActionButton = action };

    public static void ShowNotice(InfoBar notice, string? message)
    {
        notice.Message = message;
        notice.IsOpen = !string.IsNullOrEmpty(message);
    }

    public static TextBlock Placeholder() => new()
    {
        Text = "Not ported yet",
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    public static Button Button(string title, Action action, bool accent = false)
    {
        var button = new Button { Content = title };
        if (accent) button.Classes.Add("accent");
        button.Click += (_, _) => action();
        return button;
    }

    public static MenuItem MenuItem(string title, Action action)
    {
        var item = new MenuItem { Header = title };
        item.Click += (_, _) => action();
        return item;
    }

    public static Button Overflow(string name, params MenuItem[] items) => new()
    {
        Content = "…", [Avalonia.Automation.AutomationProperties.NameProperty] = name,
        Flyout = new MenuFlyout { ItemsSource = items }
    };

    public static StackPanel Row(params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.AddRange(controls);
        return row;
    }

    public static async Task<bool> ConfirmAsync(Window owner, string title, string message,
        string primary, string? secondary = null)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = Text(message),
            PrimaryButtonText = primary,
            SecondaryButtonText = secondary,
            DefaultButton = ContentDialogButton.Primary
        };
        var result = await dialog.ShowAsync(owner);
        return secondary is not null && result == ContentDialogResult.Secondary;
    }
}
