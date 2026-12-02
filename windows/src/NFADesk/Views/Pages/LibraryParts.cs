using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using NFADesk.Core;
using NFADesk.ViewModels;

namespace NFADesk.Views;

internal static class LibraryParts
{
    public static Control Header(string eyebrow, string title, string subtitle, Control action)
    {
        var text = new StackPanel
        {
            Spacing = 5,
            Children = { Heading(eyebrow), ViewParts.Text(title, 30, true), Secondary(subtitle) }
        };
        var header = Across(text, action);
        header.Margin = new Thickness(0, 0, 0, 12);
        return header;
    }

    public static Grid Across(Control left, Control right)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        right.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        Grid.SetColumn(right, 1);
        grid.Children.AddRange([left, right]);
        return grid;
    }

    public static TextBlock Secondary(string message, double size = 14)
    {
        var text = ViewParts.Text(message, size);
        text.Opacity = 0.72;
        return text;
    }

    public static TextBlock Heading(string title, int? count = null)
    {
        var text = ViewParts.Text(title.ToUpperInvariant() + (count is { } n ? $"   {n}" : ""), 12, true);
        text.Opacity = 0.72;
        if (count is not null) text.Margin = new Thickness(0, 12, 0, 0);
        return text;
    }

    public static Control Empty(string message)
    {
        var text = Secondary(message);
        text.Margin = new Thickness(0, 8);
        return text;
    }

    public static Border Card(Control content) => new()
    {
        Child = content, Padding = new Thickness(20), CornerRadius = new CornerRadius(12),
        BorderThickness = new Thickness(1),
        BorderBrush = new SolidColorBrush(Colors.Gray, 0.3)
    };

    public static DataGrid Table<T>(IReadOnlyList<T> rows, params DataGridColumn[] columns)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserReorderColumns = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, ItemsSource = rows,
            Height = Math.Clamp(rows.Count * 48 + 32, 100, 360), RowHeight = 48
        };
        foreach (var column in columns) grid.Columns.Add(column);
        return grid;
    }

    public static DataGridTemplateColumn Column<T>(string title, Func<T, Control> cell, double width = 0) where T : class => new()
    {
        Header = title, Width = width == 0 ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(width),
        CellTemplate = new FuncDataTemplate<T>((item, _) => item is null ? null : new Border
        {
            Padding = new Thickness(8, 0), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Child = cell(item)
        })
    };

    public static DataGridTemplateColumn ItemColumn() => Column<InventoryItem>("Item", ItemLabel);

    public static DataGridTemplateColumn ItemText(string title, Func<InventoryItem, string> value, double width = 0) =>
        Column<InventoryItem>(title, item => ViewParts.Text(value(item), 13), width);

    public static Control ItemLabel(InventoryItem item) => new StackPanel
    {
        Spacing = 2,
        Children =
        {
            new SelectableTextBlock { Text = item.Serial, FontWeight = FontWeight.Medium },
            Secondary(string.Join(" · ", new[] { item.Model.Length == 0 ? item.Kind : item.Model, item.Caliber,
                item.Length.Length == 0 ? "" : item.Length + "″" }.Where(value => value.Length > 0)), 12)
        }
    };

    public static string DateText(string value) => value.Length == 0 ? "—" : value;

    public static void OpenDocument(MainViewModel model, string path)
    {
        if (path.Length == 0) return;
        if (Path.IsPathFullyQualified(path)) model.OpenPath(path);
        else if (model.Workspace is { } workspace) model.OpenPath(Path.Combine(workspace, path));
    }
}
