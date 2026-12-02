using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using NFADesk.Core;

namespace NFADesk.Views;

public sealed class FilingPanel : UserControl
{
    private readonly Border turn = RunParts.Card(RunParts.Stack(6,
        RunParts.Text("Your turn in the browser", 17, true),
        RunParts.Text("1. Enter the 6-digit code from your email, click Verify"),
        RunParts.Text("2. Enter your eForms PIN, click Submit"),
        RunParts.Text("Waiting for the confirmation (up to 15 minutes)…", 12, quiet: true)),
        16, RunParts.OrangeTint, RunParts.Orange);
    private readonly StackPanel groups = RunParts.Stack(10);
    private readonly ScrollViewer scroll;
    private int? latestId;

    public FilingPanel(FilingState state)
    {
        DockPanel.SetDock(turn, Dock.Top);
        turn.Margin = new Thickness(0, 0, 0, 12);
        scroll = RunParts.Scroll(groups);
        Content = new DockPanel { Margin = new Thickness(16), Children = { turn, scroll } };
        Update(state);
    }

    internal void Update(FilingState state)
    {
        turn.IsVisible = state.YourTurn;
        var latest = state.Groups.LastOrDefault()?.Id;
        groups.Children.Clear();
        foreach (var group in state.Groups)
            groups.Children.Add(GroupCard(group, group.Id == latest));

        if (latest != latestId && latest is not null)
            Dispatcher.UIThread.Post(scroll.ScrollToEnd, DispatcherPriority.Loaded);
        latestId = latest;
    }

    private static Control GroupCard(FilingState.Group group, bool latest)
    {
        var heading = ViewParts.Row(RunParts.Text(group.Serial.Length == 0 ? "Session" : group.Serial, 16, true,
            mono: group.Serial.Length > 0));
        if (group.Serial.Length > 0 && group.Caliber.Length > 0)
            heading.Children.Add(RunParts.Text($"caliber {group.Caliber}", quiet: true));
        var status = group.Number is { } number ? RunParts.Text($"✓  Filed · application {number}", 14, true, RunParts.Green)
            : group.Failed ? RunParts.Text("×  Stopped", 14, true, RunParts.Red) : null;
        var content = RunParts.Stack(10, status is null ? heading : RunParts.Right(heading, status));

        if (group.Pages.Count > 0)
        {
            var pages = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var page in group.Pages)
            {
                Control icon = page.State switch
                {
                    FilingState.PageState.Running => RunParts.Spinner(),
                    FilingState.PageState.Ok => RunParts.Text("✓", color: RunParts.Green),
                    FilingState.PageState.Failed => RunParts.Text("×", color: RunParts.Red),
                    _ => RunParts.Text("−", quiet: true)
                };
                var cell = RunParts.Card(ViewParts.Row(icon, RunParts.Text(page.Name, 13)), 6);
                cell.Margin = new Thickness(0, 0, 6, 6);
                cell.MinWidth = 170;
                pages.Children.Add(cell);
            }
            content.Children.Add(pages);
        }

        if (group.Reads.Count > 0 && (latest || group.Reads.Any(read => !read.Ok)))
            content.Children.Add(ReadTable(group.Reads));

        foreach (var note in group.Notes)
            content.Children.Add(RunParts.Text($"{(note.Warning ? "⚠" : "×")}  {note.Text}", 13,
                color: note.Warning ? RunParts.Orange : RunParts.Red));
        return RunParts.Card(content, border: RunParts.Line);
    }

    private static Control ReadTable(IReadOnlyList<FilingState.Read> reads)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,Auto"), ColumnSpacing = 16, RowSpacing = 4 };
        void Add(params Control[] cells)
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var column = 0; column < cells.Length; column++)
            {
                Grid.SetRow(cells[column], row);
                Grid.SetColumn(cells[column], column);
                grid.Children.Add(cells[column]);
            }
        }
        Add(RunParts.Text("Field", 12, true, quiet: true), RunParts.Text("Expected", 12, true, quiet: true),
            RunParts.Text("Portal shows", 12, true, quiet: true));
        foreach (var read in reads)
            Add(RunParts.Text(read.Label, 13), RunParts.Selectable(read.Want, 13, mono: true),
                RunParts.Selectable(read.Got, 13, mono: true),
                RunParts.Text(read.Ok ? "✓" : "⚠", color: read.Ok ? RunParts.Green : RunParts.Red));
        return RunParts.Card(grid, 10);
    }
}
