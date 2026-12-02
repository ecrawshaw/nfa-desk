using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace NFADesk.Views;

internal static class ViewParts
{
    /// <summary>"1 item", "2 items".</summary>
    internal static string Count(int number, string noun) => $"{number:N0} {noun}{(number == 1 ? "" : "s")}";

    public static TextBlock Text(string? text, double size = 14, bool strong = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal,
        TextWrapping = TextWrapping.Wrap
    };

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

    public static StackPanel Row(params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.AddRange(controls);
        return row;
    }

    public static async Task<bool> ConfirmAsync(Window owner, string title, string message,
        string primary, string? secondary = null)
    {
        var dialog = new Window
        {
            Title = title, Width = 475, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var back = Button(primary, () => dialog.Close(false));
        back.IsDefault = true;
        back.IsCancel = true;
        var buttons = Row(back);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        if (secondary is not null) buttons.Children.Add(Button(secondary, () => dialog.Close(true)));
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(24), Spacing = 16,
            Children = { Text(title, 19, true), Text(message), buttons }
        };
        return await dialog.ShowDialog<bool>(owner);
    }
}
