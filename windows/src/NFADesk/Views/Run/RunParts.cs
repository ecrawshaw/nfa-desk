using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace NFADesk.Views;

internal static class RunParts
{
    public static readonly IBrush Green = Brushes.SeaGreen;
    public static readonly IBrush Orange = Brushes.DarkOrange;
    public static readonly IBrush Red = Brushes.IndianRed;
    public static readonly IBrush Blue = Brushes.DodgerBlue;
    public static readonly IBrush Line = Paint(0x33808080);
    public static readonly IBrush Panel = Paint(0x0C808080);
    public static readonly IBrush BlueTint = Paint(0x142080E0);
    public static readonly IBrush GreenTint = Paint(0x142E8B57);
    public static readonly IBrush OrangeTint = Paint(0x18FF8C00);
    public static readonly IBrush RedTint = Paint(0x14CD5C5C);
    private static readonly FontFamily Monospace = new(OperatingSystem.IsWindows() ? "Consolas" : "Menlo");

    public static IBrush Paint(uint argb) => new SolidColorBrush(Color.FromUInt32(argb));

    public static TextBlock Text(string? text, double size = 14, bool strong = false,
        IBrush? color = null, bool quiet = false, bool mono = false)
    {
        var block = ViewParts.Text(text, size, strong);
        if (color is not null) block.Foreground = color;
        if (quiet) block.Opacity = .72;
        if (mono) block.FontFamily = Monospace;
        return block;
    }

    public static SelectableTextBlock Selectable(string? text, double size = 14, bool strong = false,
        IBrush? color = null, bool quiet = false, bool mono = false)
    {
        var block = new SelectableTextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal,
            TextWrapping = TextWrapping.Wrap
        };
        if (color is not null) block.Foreground = color;
        if (quiet) block.Opacity = .72;
        if (mono) block.FontFamily = Monospace;
        return block;
    }

    public static StackPanel Stack(double spacing, params Control[] children)
    {
        var stack = new StackPanel { Spacing = spacing };
        stack.Children.AddRange(children);
        return stack;
    }

    public static Border Card(Control content, double padding = 14, IBrush? background = null, IBrush? border = null) => new()
    {
        Child = content, Background = background ?? Panel, Padding = new Thickness(padding), CornerRadius = new CornerRadius(8),
        BorderBrush = border, BorderThickness = border is null ? default : new Thickness(1)
    };

    public static DockPanel Right(Control leading, Control trailing, double gap = 10)
    {
        DockPanel.SetDock(trailing, Dock.Right);
        trailing.Margin = new Thickness(gap, 0, 0, 0);
        trailing.VerticalAlignment = VerticalAlignment.Center;
        leading.VerticalAlignment = VerticalAlignment.Center;
        return new DockPanel { Children = { trailing, leading } };
    }

    public static ScrollViewer Scroll(Control content) => new()
    {
        Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };

    public static Border Rule() => new() { Height = 1, Background = Line };

    public static ProgressBar Spinner() => new()
    {
        IsIndeterminate = true, Width = 32, VerticalAlignment = VerticalAlignment.Center
    };

    public static Button Button(string title, Action action, bool accent = false)
    {
        var button = ViewParts.Button(title, action, accent);
        button.Padding = new Thickness(12, 6);
        return button;
    }
}
