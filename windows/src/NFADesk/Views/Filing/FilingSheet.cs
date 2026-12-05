using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using NFADesk.ViewModels;

namespace NFADesk.Views;

public abstract class FilingSheet(MainViewModel model, double width, double height) : UserControl
{
    protected MainViewModel Model { get; } = model;
    protected virtual bool PreventClose => false;
    protected Window? Dialog => TopLevel.GetTopLevel(this) as Window;

    internal Window CreateWindow(string title)
    {
        var window = new Window
        {
            Title = title, Width = width, Height = height, MinWidth = Math.Min(width, 500), MinHeight = 360,
            DataContext = Model, Content = this, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        window.Closing += (_, args) => { if (PreventClose) args.Cancel = true; };
        return window;
    }

    protected void Close() => Dialog?.Close();

    protected async Task CloseThenAsync(Action next)
    {
        if (Dialog is null || PreventClose) return;
        Close();
        await Task.Delay(400);
        next();
    }

    protected Button CloseButton(string title = "Cancel", bool isDefault = false)
    {
        var button = ViewParts.Button(title, Close);
        button.IsCancel = true;
        button.IsDefault = isDefault;
        return button;
    }
}

internal static class FilingControls
{
    public static Control Layout(Control header, Control body, Control footer, double spacing = 16)
    {
        var grid = new Grid { Classes = { "page" }, RowDefinitions = new("Auto,*,Auto"), RowSpacing = spacing };
        grid.Children.Add(header);
        Grid.SetRow(body, 1);
        grid.Children.Add(body);
        Grid.SetRow(footer, 2);
        grid.Children.Add(footer);
        return grid;
    }

    public static StackPanel Stack(double spacing, params Control[] children)
    {
        var panel = new StackPanel { Spacing = spacing };
        panel.Children.AddRange(children);
        return panel;
    }

    public static Control Footer(Control? note, params Control[] buttons)
    {
        var row = ViewParts.Row(buttons);
        row.HorizontalAlignment = HorizontalAlignment.Right;
        if (note is null) return row;
        var panel = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(row, Dock.Right);
        row.Margin = new Thickness(12, 0, 0, 0);
        note.VerticalAlignment = VerticalAlignment.Center;
        panel.Children.Add(row);
        panel.Children.Add(note);
        return panel;
    }

    public static Control Scroll(Control content) => new ScrollViewer { Content = content, Padding = new Thickness(0, 0, 16, 0) };
    public static Control Loading(string message) => new Border
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Padding = new Thickness(16),
        Child = Stack(8, new ProgressBar { IsIndeterminate = true, Height = 4 }, ViewParts.Text(message))
    };

    public static SelectableTextBlock Label(string? text, IBrush? color = null, double size = 14, bool strong = false)
    {
        var label = ViewParts.TextOf(new SelectableTextBlock { IsTabStop = false }, text, ViewParts.TextStyle(size, strong));
        if (color is not null) ViewParts.ApplyTone(label, color);
        return label;
    }

    public static TextBlock Secondary(string text, double size = 14, bool strong = false)
    {
        var label = ViewParts.Text(text, size, strong);
        label.Classes.Add("secondary");
        return label;
    }

    public static IBrush ErrorBrush => ViewParts.ErrorBrush;
    public static IBrush WarningBrush => ViewParts.WarningBrush;
    public static IBrush SuccessBrush => ViewParts.SuccessBrush;
    public static FontFamily Monospace { get; } = new("Consolas, Menlo, monospace");

    public static void ShowText(SelectableTextBlock label, string? text)
    {
        label.Text = text;
        label.IsVisible = !string.IsNullOrEmpty(text);
    }

    // Preserve selection and copy for error details inside the notice.
    public static InfoBar ErrorNotice(string? text = null)
    {
        var notice = ViewParts.Notice(InfoBarSeverity.Error);
        notice.Content = Label(text, ErrorBrush);
        ShowText(notice, text);
        return notice;
    }

    public static void ShowText(InfoBar notice, string? text)
    {
        if (notice.Content is SelectableTextBlock label)
        {
            label.Text = text;
            label.Margin = new Thickness(0, 0, 16, 12);
            notice.IsOpen = !string.IsNullOrEmpty(text);
        }
        else ViewParts.ShowNotice(notice, text);
    }

    public static Border Card(Control child) => ViewParts.Card(child);

    public static void AddRow(Grid grid, params Control[] cells)
    {
        var index = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var column = 0; column < cells.Length; column++)
        {
            Grid.SetColumn(cells[column], column);
            Grid.SetRow(cells[column], index);
            grid.Children.Add(cells[column]);
        }
    }

    public static TextBlock FieldLabel(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };

    public static T Named<T>(T control, string name) where T : Control
    {
        AutomationProperties.SetName(control, name);
        return control;
    }

    public static ComboBox Picker<T>(IEnumerable<T> items, Func<T, string> display, string label) =>
        Named(new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = items,
            // The selection box can build this template before there is a selected item.
            ItemTemplate = new FuncDataTemplate<T>((item, _) => item is null ? null : ViewParts.Text(display(item), 14))
        }, label);

    public static DataGrid Table(IEnumerable<object> rows, double height) => new()
    {
        ItemsSource = rows, Height = height, AutoGenerateColumns = false, IsReadOnly = true,
        CanUserSortColumns = false, CanUserReorderColumns = false, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
        HeadersVisibility = DataGridHeadersVisibility.Column, RowHeight = 32
    };

    public static void Column(DataGrid table, string title, string property, double? width = null) =>
        table.Columns.Add(new DataGridTextColumn
        {
            Header = title, Binding = new Binding(property), Width = width is { } value
                ? new DataGridLength(value) : new DataGridLength(1, DataGridLengthUnitType.Star)
        });
}
