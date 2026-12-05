using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using NFADesk.Core;
using NFADesk.ViewModels;

namespace NFADesk.Views;

internal static class LibraryParts
{
    public static Control Header(string title, string subtitle, Control action, Control? overflow = null)
    {
        var text = new StackPanel
        {
            Spacing = 4,
            Children = { ViewParts.Title(title), Secondary(subtitle) }
        };
        var actions = overflow is null ? action : ViewParts.Row(action, overflow);
        return Across(text, actions);
    }

    public static Grid Across(Control left, Control right)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 16 };
        right.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        Grid.SetColumn(right, 1);
        grid.Children.AddRange([left, right]);
        return grid;
    }

    public static TextBlock Secondary(string message, double size = 14)
    {
        var text = ViewParts.Text(message, size);
        text.Classes.Add("secondary");
        return text;
    }

    public static Control Heading(string title, int? count = null)
    {
        if (count is null) return ViewParts.BodyStrong(title);
        var row = ViewParts.Row(ViewParts.BodyStrong(title), new FluentAvalonia.UI.Controls.InfoBadge { Value = count.Value });
        return row;
    }

    public static Control Empty(string message) => Secondary(message);

    public static Border Card(Control content) => ViewParts.Card(content);

    public static Border SectionCard(Control heading, Control content) =>
        Card(new StackPanel { Spacing = 12, Children = { heading, content } });

    public static DataGrid Table<T>(IReadOnlyList<T> rows, params DataGridColumn[] columns)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserReorderColumns = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, ItemsSource = rows,
            Height = Math.Clamp(rows.Count * 48 + 34, 82, 360), RowHeight = 48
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
            ViewParts.TextOf(new SelectableTextBlock(), item.Serial, "body-strong"),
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
