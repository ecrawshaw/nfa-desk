using NFADesk.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace NFADesk.Views;

internal static class RunParts
{
    public static IBrush Green => ViewParts.SuccessBrush;
    public static IBrush Orange => ViewParts.WarningBrush;
    public static IBrush Red => ViewParts.ErrorBrush;
    public static IBrush Blue => ViewParts.ThemeBrush("AccentTextFillColorPrimaryBrush");
    public static IBrush Line => ViewParts.ThemeBrush("DividerStrokeColorDefaultBrush");
    public static IBrush Panel => ViewParts.ThemeBrush("CardBackgroundFillColorDefaultBrush");
    public static IBrush BlueTint => ViewParts.ThemeBrush("SystemFillColorAttentionBackgroundBrush");
    public static IBrush GreenTint => ViewParts.ThemeBrush("SystemFillColorSuccessBackgroundBrush");
    public static IBrush OrangeTint => ViewParts.ThemeBrush("SystemFillColorCautionBackgroundBrush");
    public static IBrush RedTint => ViewParts.ThemeBrush("SystemFillColorCriticalBackgroundBrush");
    private static readonly FontFamily Monospace = new(Platform.CurrentOS switch { HostOS.Windows => "Consolas", HostOS.Mac => "Menlo", _ => "DejaVu Sans Mono, Liberation Mono, monospace" });

    public static TextBlock Text(string? text, double size = 14, bool strong = false,
        IBrush? color = null, bool quiet = false, bool mono = false)
    {
        var block = ViewParts.Text(text, size, strong);
        if (quiet) block.Classes.Add("secondary");
        if (color is not null) ViewParts.ApplyTone(block, color);
        if (mono) block.FontFamily = Monospace;
        return block;
    }

    public static SelectableTextBlock Selectable(string? text, double size = 14, bool strong = false,
        IBrush? color = null, bool quiet = false, bool mono = false)
    {
        var block = ViewParts.TextOf(new SelectableTextBlock(), text, ViewParts.TextStyle(size, strong));
        if (quiet) block.Classes.Add("secondary");
        if (color is not null) ViewParts.ApplyTone(block, color);
        if (mono) block.FontFamily = Monospace;
        return block;
    }

    public static StackPanel Stack(double spacing, params Control[] children)
    {
        var stack = new StackPanel { Spacing = spacing };
        stack.Children.AddRange(children);
        return stack;
    }

    public static Border Card(Control content, double padding = 16, IBrush? background = null, IBrush? border = null)
    {
        var card = ViewParts.Card(content, padding);
        if (background is not null) card.Background = background;
        if (border is not null) card.BorderBrush = border;
        return card;
    }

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

    public static Border Rule() => new() { Height = 1, Classes = { "rule" } };

    public static ProgressBar Spinner() => new()
    {
        IsIndeterminate = true, Width = 32, VerticalAlignment = VerticalAlignment.Center
    };

    public static Button Button(string title, Action action, bool accent = false)
    {
        return ViewParts.Button(title, action, accent);
    }
}
