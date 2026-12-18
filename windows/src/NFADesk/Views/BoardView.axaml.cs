using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using NFADesk.Core;
using NFADesk.ViewModels;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;

namespace NFADesk.Views;

public sealed partial class BoardView : UserControl
{
    private static readonly string[] Statuses = ["Queued", "Pending", "Approved", "Built", "Needs attention"];
    private static readonly string[] EmptyLanes =
        ["Your next Form 1 starts here.", "No applications waiting on ATF.", "Approvals ready to build appear here.",
            "Completed builds appear here.", "Nothing needs attention."];
    private static readonly FontFamily Mono = new("Consolas, Menlo, monospace");
    private MainViewModel model = null!;
    private readonly HashSet<string> selection = [];
    private readonly Dictionary<string, Border> renderedCards = [];
    private readonly DataGrid table;
    private readonly ScrollViewer lanes;
    private readonly TextBox search;
    private readonly ComboBox filter;
    private Window? details;
    private bool tableMode;
    private bool synchronizingSelection;
    private bool removing;

    public BoardView()
    {
        AvaloniaXamlLoader.Load(this);
        table = Get<DataGrid>("InventoryTable");
        lanes = Get<ScrollViewer>("Lanes");
        search = Get<TextBox>("Search");
        filter = Get<ComboBox>("Filter");
        DataContextChanged += (_, _) =>
        {
            if (model is null && DataContext is MainViewModel vm) Connect(vm);
        };
    }

    public BoardView(MainViewModel model) : this() => DataContext = model;

    private void Connect(MainViewModel model)
    {
        this.model = model;
        filter.ItemsSource = new[] { "All statuses" }.Concat(Statuses);
        filter.SelectedIndex = Array.IndexOf(Statuses, model.Filter) + 1;
        search.Text = model.Search;
        search.TextChanged += (_, _) => model.Search = search.Text ?? "";
        filter.SelectionChanged += (_, _) => model.Filter = filter.SelectedIndex <= 0 ? "All" : Statuses[filter.SelectedIndex - 1];
        KeyBindings.Add(new KeyBinding
        {
            Gesture = new KeyGesture(Key.F, OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control),
            Command = new CommunityToolkit.Mvvm.Input.RelayCommand(() => { search.Focus(); search.SelectAll(); })
        });
        Get<Button>("NextAction").Click += (_, _) =>
        {
            if (model.Overview?.Configured == true) model.ShowSetup = true;
            else model.ShowSettings = true;
        };
        Get<Button>("BoardMode").Click += (_, _) => ChangeMode(false);
        Get<Button>("TableMode").Click += (_, _) => ChangeMode(true);
        Get<Button>("FileSelected").Click += (_, _) => model.OpenFiling(SelectedItems().Select(item => item.Serial).ToArray());
        Get<Button>("Practice").Click += (_, _) => model.OpenBrowserJob(BrowserJobMode.Practice,
            SelectedItems().Select(item => item.Serial).ToArray());
        Get<Button>("Remove").Click += async (_, _) => await RemoveSelectedAsync();
        Get<Button>("Clear").Click += (_, _) => { selection.Clear(); RenderItems(); };
        lanes.SizeChanged += (_, _) => SizeLanes();
        BuildTable();
        model.PropertyChanged += (_, args) =>
        {
            switch (args.PropertyName)
            {
                case nameof(MainViewModel.Snapshot):
                    selection.IntersectWith(model.Snapshot.Items.Where(item => item.PipelineStatus == "Queued").Select(item => item.Id));
                    RenderItems();
                    RenderSummary();
                    break;
                case nameof(MainViewModel.Search):
                    if (search.Text != model.Search) search.Text = model.Search;
                    RenderItems();
                    break;
                case nameof(MainViewModel.Filter):
                    filter.SelectedIndex = Array.IndexOf(Statuses, model.Filter) + 1;
                    RenderItems();
                    break;
                case nameof(MainViewModel.TrustName):
                case nameof(MainViewModel.LastRefreshed):
                    RenderSummary();
                    break;
                case nameof(MainViewModel.Overview):
                    RenderNextSteps();
                    break;
                case nameof(MainViewModel.Running):
                case nameof(MainViewModel.ActiveRun):
                case nameof(MainViewModel.CanUseWorkspace):
                    UpdateEnabled();
                    break;
            }
        };
        ChangeMode(false);
        RenderSummary();
        RenderNextSteps();
        UpdateEnabled();
    }

    private T Get<T>(string name) where T : Control => this.FindControl<T>(name)!;
    private void Text(string name, string? value) => Get<TextBlock>(name).Text = value;

    private void ChangeMode(bool showTable)
    {
        tableMode = showTable;
        lanes.IsVisible = !showTable;
        table.IsVisible = showTable;
        Get<Border>("TableCard").IsVisible = showTable;
        Get<Button>("BoardMode").Classes.Set("mode-active", !showTable);
        Get<Button>("TableMode").Classes.Set("mode-active", showTable);
        RenderItems();
    }

    private void RenderSummary()
    {
        var items = model.Snapshot.Items;
        var summary = Get<StackPanel>("Summary");
        var pending = items.Where(item => item.PipelineStatus == "Pending").ToArray();
        var oldest = pending.Select(item => item.FilingAge).Max();
        summary.Children.Clear();
        summary.Children.Add(ViewParts.Row(StatusDot("Queued", 6), ViewParts.Caption($"{items.Count(i => i.PipelineStatus == "Queued")} ready to file")));
        summary.Children.Add(ViewParts.Row(StatusDot("Pending", 6), ViewParts.Caption($"{pending.Length} pending" + (oldest is int days ? $" · {days} days" : ""))));
        summary.Children.Add(ViewParts.Row(StatusDot("Approved", 6), ViewParts.Caption($"{items.Count(i => i.PipelineStatus == "Approved")} ready to build")));
        Text("Checked", model.Snapshot.Remote
            ? (model.Snapshot.Seen.Length == 0 ? "Server snapshot · not synced yet" : $"Last synced {model.Snapshot.Seen}")
            : (model.LastRefreshed is { } date ? $"Last checked {date:MMM d, h:mm tt}" : "Not checked yet"));
        Text("Storage", model.Snapshot.Remote ? "Server snapshot" : $"Your inventory stays on {MainWindow.ThisComputer}");
        Text("Total", ViewParts.Count(items.Length, "item") + (model.TrustName.Length == 0 ? "" : $" · {model.TrustName}"));
    }

    private void RenderNextSteps()
    {
        var overview = model.Overview;
        var next = Get<InfoBar>("NextSteps");
        next.IsOpen = overview is not null && (!overview.Configured || overview.Problems.Length > 0);
        if (overview is null) return;
        next.Severity = overview.Configured ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
        next.Title = overview.Configured ? "Settings need attention" : "Set up your details";
        next.Message = overview.Configured ? string.Join(" · ", overview.Problems.Take(2))
            : "Add your applicant details, responsible persons, CLEO and documents.";
        Get<Button>("NextAction").Content = overview.Configured ? "Check setup" : "Start setup";
    }

    private void RenderItems()
    {
        var items = model.VisibleItems.ToArray();
        Get<TextBlock>("EmptyTable").IsVisible = tableMode && items.Length == 0;
        if (tableMode)
        {
            synchronizingSelection = true;
            try
            {
                table.ItemsSource = items;
                foreach (var item in items.Where(item => selection.Contains(item.Id))) table.SelectedItems.Add(item);
            }
            finally { synchronizingSelection = false; }
        }
        else
        {
            renderedCards.Clear();
            var columns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            for (var i = 0; i < Statuses.Length; i++)
            {
                var status = Statuses[i];
                if (status == "Needs attention" && !model.Snapshot.Items.Any(item => item.PipelineStatus == status)) continue;
                columns.Children.Add(Lane(status, items.Where(item => item.PipelineStatus == status).ToArray(), EmptyLanes[i]));
            }
            lanes.Content = columns;
            SizeLanes();
        }
        UpdateSelection();
    }

    private void SizeLanes()
    {
        if (lanes.Content is not StackPanel columns || columns.Children.Count == 0) return;
        var count = columns.Children.Count;
        var width = Math.Max(168, Math.Floor((lanes.Bounds.Width - columns.Spacing * (count - 1)) / count));
        foreach (var column in columns.Children) column.Width = width;
    }

    private Border Lane(string status, InventoryItem[] items, string empty)
    {
        var title = ViewParts.BodyStrong(status);
        title.VerticalAlignment = VerticalAlignment.Center;
        var count = ViewParts.Caption(items.Length.ToString());
        count.VerticalAlignment = VerticalAlignment.Center;
        var header = ViewParts.Row(StatusDot(status, 8), title, count);
        header.Margin = new Thickness(0, 0, 0, 12);
        DockPanel.SetDock(header, Dock.Top);
        var cards = new StackPanel { Spacing = 8 };
        foreach (var item in items) cards.Children.Add(Card(item));
        if (items.Length == 0)
        {
            var message = ViewParts.Caption(model.Search.Length == 0 && model.Filter == "All" ? empty : "No matching items");
            message.Margin = new Thickness(4, 8);
            cards.Children.Add(message);
        }
        if (status == "Queued")
        {
            var add = new Button { Content = "+  Add items", Flyout = MainWindow.AddItemsFlyout(model) };
            cards.Children.Add(add);
        }
        var lane = new Border
        {
            Classes = { "card", "lane" },
            Padding = new Thickness(12),
            Child = new DockPanel
            {
                Children = { header, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = cards } }
            }
        };
        return lane;
    }

    private static string Tone(string status) => status == "Needs attention" ? "attention" : status.ToLowerInvariant();

    private static Ellipse StatusDot(string status, double size) => new()
    {
        Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, Classes = { "status-dot", Tone(status) }
    };

    private Border Card(InventoryItem item)
    {
        var serial = ViewParts.BodyStrong(item.Serial);
        serial.FontFamily = Mono;
        var heading = new StackPanel { Spacing = 4, Children = { serial, ViewParts.Caption(item.DisplayModel) } };
        var open = ViewParts.Button("", () => OpenDetails(item));
        open.Content = heading;
        open.HorizontalAlignment = HorizontalAlignment.Stretch;
        open.Classes.AddRange(["quiet", "item-details"]);
        AutomationProperties.SetName(open, $"Details for {item.Serial}");
        var top = new DockPanel();
        var attributes = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
        if (item.Caliber.Length > 0) attributes.Children.Add(ViewParts.Chip(item.Caliber));
        attributes.Children.Add(ViewParts.Chip(item.Length.Length == 0 ? "— OAL" : item.Length + "″ OAL"));
        var status = ViewParts.Chip(item.PipelineStatus, Tone(item.PipelineStatus), status: true);
        status.HorizontalAlignment = HorizontalAlignment.Left;
        var body = new StackPanel { Spacing = 8, Children = { top, attributes, status } };
        var border = ViewParts.Card(body, 8);
        renderedCards[item.Id] = border;
        if (item.PipelineStatus == "Queued")
        {
            var check = new CheckBox { IsChecked = selection.Contains(item.Id), Padding = new Thickness(0), MinWidth = 24 };
            AutomationProperties.SetName(check, $"Select {item.Serial}");
            DockPanel.SetDock(check, Dock.Right);
            top.Children.Add(check);
            check.IsCheckedChanged += (_, _) =>
            {
                if (check.IsChecked == true) selection.Add(item.Id);
                else selection.Remove(item.Id);
                UpdateSelection();
            };
        }
        top.Children.Add(open);
        if (item.PipelineStatus == "Queued") return border;

        body.Children.Add(new Separator());
        if (item.PipelineStatus == "Pending")
            body.Children.Add(ViewParts.Text(item.FilingAge is { } days ? $"Filed {days} days ago" :
                item.Filed.Length == 0 ? "Filed · date unavailable" : $"Filed {item.Filed}", 11));
        else if (item.Status == "approved")
        {
            body.Children.Add(ViewParts.Text(item.Built ? "Built" :
                $"Approved {(item.Approved.Length == 0 ? "· date unavailable" : item.Approved)}", 11));
            if (!item.Built) body.Children.Add(Link("Record build →", () => OpenDetails(item)));
        }
        else AddAttentionActions(body, item);
        return border;
    }

    private static Button Link(string text, Action action)
    {
        var button = ViewParts.Button(text, action);
        button.Classes.Add("quiet");
        return button;
    }

    private void AddAttentionActions(Panel panel, InventoryItem item)
    {
        if (item.Status == "pending")
        {
            panel.Children.Add(ViewParts.Text("Run interrupted", 12));
            panel.Children.Add(Link("Resolve →", () =>
            {
                details?.Close();
                model.ShowResolve = true;
            }));
        }
        else if (item.Status == "disapproved")
        {
            panel.Children.Add(ViewParts.Text("Disapproved", 12));
            panel.Children.Add(Link("Re-file →", () =>
            {
                details?.Close();
                model.OpenFiling([item.Serial], force: true);
            }));
        }
    }

    private void BuildTable()
    {
        table.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Serial", MinWidth = 100, Width = new DataGridLength(1, DataGridLengthUnitType.Star),
            SortMemberPath = nameof(InventoryItem.Serial),
            CellTemplate = new FuncDataTemplate<InventoryItem>((item, _) =>
            {
                if (item is null) return null;
                var button = Link(item.Serial, () => OpenDetails(item));
                button.FontFamily = Mono;
                return button;
            })
        });
        Column("Model", nameof(InventoryItem.DisplayModel), new DataGridLength(1, DataGridLengthUnitType.Star));
        Column("Caliber", nameof(InventoryItem.Caliber), new DataGridLength(88));
        Column("OAL", nameof(InventoryItem.Length), new DataGridLength(72));
        Column("Status", nameof(InventoryItem.PipelineStatus), new DataGridLength(115));
        Column("Filed", nameof(InventoryItem.Filed), new DataGridLength(100));
        Column("Approved", nameof(InventoryItem.Approved), new DataGridLength(100));
        table.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Actions", CanUserSort = false, MinWidth = 105, CellTemplate = new FuncDataTemplate<InventoryItem>((item, _) =>
            {
                if (item is null) return null;
                if (item.PipelineStatus != "Needs attention")
                    return Link(item.PipelineStatus == "Approved" ? "Record build" : "Details", () => OpenDetails(item));
                var actions = new StackPanel { Spacing = 2, Margin = new Thickness(0, 5) };
                AddAttentionActions(actions, item);
                return actions;
            })
        });
        table.SelectionChanged += (_, args) =>
        {
            if (synchronizingSelection) return;
            foreach (var item in args.RemovedItems.OfType<InventoryItem>()) selection.Remove(item.Id);
            foreach (var item in args.AddedItems.OfType<InventoryItem>().Where(item => item.PipelineStatus == "Queued"))
                selection.Add(item.Id);
            UpdateSelection();
        };
        table.DoubleTapped += (_, _) => { if (table.SelectedItem is InventoryItem item) OpenDetails(item); };
        table.ContextMenu = new ContextMenu
        {
            Items = { ViewParts.MenuItem("Details…", () =>
            {
                if (table.SelectedItems.Count == 1 && table.SelectedItem is InventoryItem item) OpenDetails(item);
            }) }
        };
    }

    private void Column(string title, string property, DataGridLength width) => table.Columns.Add(new DataGridTextColumn
    {
        Header = title, Binding = new Binding(property), Width = width,
        SortMemberPath = property switch
        {
            nameof(InventoryItem.Length) => nameof(InventoryItem.NumericLength),
            nameof(InventoryItem.Filed) => nameof(InventoryItem.FiledSortDate),
            nameof(InventoryItem.Approved) => nameof(InventoryItem.ApprovedSortDate),
            _ => property
        }
    });

    private InventoryItem[] SelectedItems() => model.Snapshot.Items
        .Where(item => selection.Contains(item.Id) && item.PipelineStatus == "Queued").ToArray();

    private void UpdateSelection()
    {
        foreach (var (id, card) in renderedCards) card.Classes.Set("selected", selection.Contains(id));
        var count = SelectedItems().Length;
        Get<Border>("SelectionBar").IsVisible = count > 0;
        Text("SelectedCount", $"{count} selected");
        Get<Button>("FileSelected").Content = count == 1 ? "File 1 Form 1" : $"File {count} Form 1s";
        Get<Button>("Practice").IsEnabled = count == 1;
    }

    private void UpdateEnabled()
    {
        IsEnabled = !model.Running && model.ActiveRun is null && !removing;
    }

    private async Task RemoveSelectedAsync()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || removing || !model.CanUseWorkspace) return;
        var targets = SelectedItems();
        if (targets.Length == 0 || !await ViewParts.ConfirmAsync(owner, $"Remove {targets.Length} queued items?",
                "These items have not been filed. This removes them from your queue.", "Cancel", "Remove")) return;

        removing = true;
        UpdateEnabled();
        var removed = 0;
        try
        {
            foreach (var item in targets)
            {
                await model.EngineAsync<Ignored>("remove", new { item.Serial });
                removed++;
            }
        }
        catch (Exception ex) { model.Error = ex.Message; }
        finally
        {
            selection.Clear();
            RenderItems();
            removing = false;
            UpdateEnabled();
            if (removed > 0) model.DidWrite($"Removed {removed} queued items");
        }
    }

    private void OpenDetails(InventoryItem record)
    {
        if (details is not null || TopLevel.GetTopLevel(this) is not Window owner || !model.CanUseWorkspace) return;
        var item = model.Snapshot.Items.FirstOrDefault(i => i.Id == record.Id) ?? record;
        var window = new Window
        {
            Title = "Item details", Width = 390, Height = 470, MinWidth = 310, MinHeight = 250,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var body = new StackPanel { Spacing = 11, Margin = new Thickness(18) };
        var serial = ViewParts.Text(item.Serial, 18, true);
        serial.FontFamily = Mono;
        body.Children.Add(serial);
        body.Children.Add(ViewParts.Text(item.DisplayModel));
        body.Children.Add(ViewParts.Text(item.PipelineStatus, 14, true));
        if (item.Filed.Length > 0) body.Children.Add(ViewParts.Text($"Filed  {item.Filed}"));
        if (item.Approved.Length > 0) body.Children.Add(ViewParts.Text($"Approved  {item.Approved}"));
        if (item.Application.Length > 0) body.Children.Add(ViewParts.Text($"Application  {InventoryItem.Masked(item.Application)}"));
        if (item.Conditions.Length > 0) body.Children.Add(ViewParts.Text(item.Conditions, 12));
        body.Children.Add(new Separator());
        var itemActions = new ItemActions(model, item, window);
        body.Children.Add(itemActions);
        if (item.Pdf.Length > 0)
            body.Children.Add(ViewParts.Button("Open approval PDF", () =>
            {
                if (model.Workspace is { } folder) model.OpenPath(Path.GetFullPath(item.Pdf, folder));
            }));
        AddAttentionActions(body, item);
        body.Children.Add(new Button { Content = "Close", IsCancel = true, Command = new CommunityToolkit.Mvvm.Input.RelayCommand(window.Close) });
        window.Content = new ScrollViewer { Content = body };
        window.Closing += (_, args) => args.Cancel = itemActions.Working;
        model.Selected = item.Id;
        details = window;
        window.Closed += (_, _) => { details = null; model.Selected = null; };
        _ = window.ShowDialog(owner);
    }
}
