using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using NFADesk.Core;
using NFADesk.ViewModels;
using NFADesk.ViewModels.Pages;
using static NFADesk.Views.LibraryParts;

namespace NFADesk.Views;

public sealed class CleoPacketsPage : UserControl
{
    private readonly MainViewModel model;
    private readonly PacketSelection selection = new();
    private readonly StackPanel applications = new() { Spacing = 10 };
    private readonly TextBlock count = Secondary("", 12);
    private readonly CheckBox selectAll = new() { Content = "Select all filed items" };
    private readonly Button make;
    private InventoryItem[] filed = [];
    private bool updatingSelection;
    private event Action? SelectionChanged;

    public CleoPacketsPage(MainViewModel model, Control? overflow = null)
    {
        this.model = model;
        make = ViewParts.Button("Make packets", () =>
        {
            var selected = selection.Selected(filed);
            if (selected.Length > 0) model.OpenBrowserJob(BrowserJobMode.CleoPackets, selected);
        }, true);
        selectAll.IsCheckedChanged += (_, _) =>
        {
            if (updatingSelection) return;
            selection.SetAll(filed, selectAll.IsChecked == true);
            UpdateSelection();
        };
        Content = new ScrollViewer
        {
            Padding = new Thickness(0, 0, 16, 0),
            Content = new StackPanel
            {
                Classes = { "page" }, Spacing = 16,
                Children =
                {
                    Header("CLEO packets", "Prepare the copies. Generating a packet does not send it.", make, overflow),
                    Card(applications),
                    DocumentLibrary.Create(model, "CLEO packets")
                }
            }
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        model.PropertyChanged += ModelChanged;
        Render();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        model.PropertyChanged -= ModelChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.Workspace) or nameof(MainViewModel.Snapshot)) Render();
        else if (e.PropertyName == nameof(MainViewModel.CanUseWorkspace)) UpdateSelection();
    }

    private void Render()
    {
        selection.UseWorkspace(model.Workspace);
        filed = model.Snapshot.Items.Where(item => item.Status == "filed").ToArray();
        applications.Children.Clear();
        applications.Children.Add(Heading("Filed applications", filed.Length));
        if (filed.Length == 0) applications.Children.Add(Empty("No filed applications are ready for packets."));
        else applications.Children.AddRange([selectAll,
            Table(filed, Column<InventoryItem>("Select", SelectItem, 84), ItemText("Serial number", item => item.Serial),
                ItemText("Filed", item => DateText(item.Filed), 130), ItemText("Application", item => item.Application)), count]);
        UpdateSelection();
    }

    private CheckBox SelectItem(InventoryItem item)
    {
        var check = new CheckBox { IsChecked = selection.Contains(item.Serial), Padding = new Thickness(0), MinWidth = 0 };
        AutomationProperties.SetName(check, $"Select {item.Serial}");
        void Refresh() => check.IsChecked = selection.Contains(item.Serial);
        check.AttachedToVisualTree += (_, _) => { SelectionChanged += Refresh; Refresh(); };
        check.DetachedFromVisualTree += (_, _) => SelectionChanged -= Refresh;
        check.IsCheckedChanged += (_, _) =>
        {
            if (updatingSelection) return;
            selection.Set(item.Serial, check.IsChecked == true);
            UpdateSelection();
        };
        return check;
    }

    private void UpdateSelection()
    {
        var selected = selection.Selected(filed).Length;
        updatingSelection = true;
        selectAll.IsChecked = filed.Length > 0 && selected == filed.Length;
        SelectionChanged?.Invoke();
        updatingSelection = false;
        count.Text = $"{selected} selected · Copies use each application's filed date.";
        make.IsEnabled = selected > 0 && model.CanUseWorkspace;
    }
}
