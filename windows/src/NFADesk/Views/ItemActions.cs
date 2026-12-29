using Avalonia.Controls;
using Avalonia.Media;
using NFADesk.Core;
using NFADesk.ViewModels;

namespace NFADesk.Views;

public sealed class ItemActions : UserControl
{
    private readonly MainViewModel model;
    private readonly Window owner;
    private readonly FluentAvalonia.UI.Controls.InfoBar error = FilingControls.ErrorNotice();
    private readonly StackPanel body = new() { Spacing = 9 };
    private InventoryItem item;

    public bool Working { get; private set; }

    public ItemActions(MainViewModel model, InventoryItem item, Window owner)
    {
        this.model = model;
        this.item = item;
        this.owner = owner;
        Content = body;
        Render();
        owner.Closed += OnOwnerClosed;
        model.PropertyChanged += OnModelChanged;
    }

    private void OnOwnerClosed(object? sender, EventArgs args) => model.PropertyChanged -= OnModelChanged;

    private void OnModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(MainViewModel.Snapshot) || Working) return;
        var updated = model.Snapshot.Items.FirstOrDefault(row => row.Id == item.Id) ??
            model.Snapshot.Items.FirstOrDefault(row => row.Serial == item.Serial);
        if (updated is null) { owner.Close(); return; }
        if (updated == item) return;
        item = updated;
        Render();
    }

    private void Render()
    {
        body.Children.Clear();
        if (item.PipelineStatus == "Queued") Queued();
        else if (item.Status == "approved" && item.Id.StartsWith("inventory:", StringComparison.Ordinal)) Build();
        else if (item.IsWaiting) Waiting();
        body.Children.Add(error);
    }

    private void Queued()
    {
        body.Children.Add(ViewParts.Text("QUEUED · NOT FILED YET", 10, true));
        var serial = Field("Serial", item.Serial);
        var caliber = Field("Caliber", item.Caliber);
        var length = Field("Overall length (in)", item.Length);
        var save = new Button { Content = "Save Changes", Classes = { "accent" }, IsEnabled = false };
        void Check(object? s, TextChangedEventArgs a) =>
            save.IsEnabled = serial.Text != item.Serial || caliber.Text != item.Caliber || length.Text != item.Length;

        serial.TextChanged += Check;
        caliber.TextChanged += Check;
        length.TextChanged += Check;
        save.Click += async (_, _) =>
        {
            var writtenSerial = serial.Text ?? "";
            var updated = await WriteAsync("edit", new
            {
                item.Serial,
                Changes = new { SerialNumber = writtenSerial, Caliber = caliber.Text ?? "", OverallLength = length.Text ?? "" }
            }, $"Updated {writtenSerial}");
            if (updated && !string.Equals(item.Serial, writtenSerial.Trim(), StringComparison.OrdinalIgnoreCase)) owner.Close();
        };
        var remove = ViewParts.Button("Remove…", async () =>
        {
            if (await ViewParts.ConfirmAsync(owner, $"Remove {item.Serial} from the queue?",
                    "It hasn't been filed. Nothing is sent anywhere.", "Cancel", "Remove") &&
                await WriteAsync("remove", new { item.Serial }, $"Removed {item.Serial}"))
                owner.Close();
        });
        body.Children.Add(ViewParts.Row(save, remove));
    }

    private void Waiting()
    {
        body.Children.Add(ViewParts.Text("Filed items are the record of what was submitted, so they can't be changed.", 12));
        body.Children.Add(new Separator());
        body.Children.Add(ViewParts.Text("ALREADY APPROVED?", 10, true));
        body.Children.Add(ViewParts.Text("If Check approvals doesn't pick it up, record the approval yourself.", 12));
        var date = Field("Approval date (MM/DD/YYYY, optional)", "");
        body.Children.Add(ViewParts.Row(ViewParts.Button("Mark Approved…", async () =>
        {
            if (await ViewParts.ConfirmAsync(owner, $"Mark {item.Serial} approved?",
                    "Only do this if you have the approved Form 1 from ATF. This changes your records here, not anything in eForms.",
                    "Cancel", "Mark Approved"))
                await WriteAsync("mark_approved", new { item.Serial, Date = date.Text ?? "" }, $"{item.Serial} marked approved");
        })));
    }

    private void Build()
    {
        body.Children.Add(ViewParts.Text("BUILD", 10, true));
        var design = Field("What it is (design)", item.Design);
        var save = ViewParts.Button(item.Built ? "Save Design" : "Record build", async () =>
        {
            await WriteAsync("set_built", new { item.Serial, Design = design.Text ?? "" }, $"{item.Serial} marked built");
        }, true);
        save.IsEnabled = !item.Built;
        design.TextChanged += (_, _) => save.IsEnabled = !item.Built || design.Text != item.Design;
        var buttons = ViewParts.Row(save);
        if (item.Built)
            buttons.Children.Add(ViewParts.Button("Clear Built…", async () =>
            {
                if (await ViewParts.ConfirmAsync(owner, $"Clear the build record for {item.Serial}?",
                        "For a suppressor marked built by mistake.", "Cancel", "Clear"))
                    await WriteAsync("clear_built", new { item.Serial }, $"Cleared {item.Serial}");
            }));
        body.Children.Add(buttons);
        body.Children.Add(ViewParts.Text("Only approved Form 1s can be built.", 12));
        if (!item.Manual || item.Built) return;
        body.Children.Add(new Separator());
        body.Children.Add(ViewParts.Text("You marked this approved. eForms hasn't confirmed it.", 12));
        body.Children.Add(ViewParts.Row(ViewParts.Button("Undo Approved…", async () =>
        {
            if (await ViewParts.ConfirmAsync(owner, $"Put {item.Serial} back to pending?",
                    "For an item marked approved by mistake.", "Cancel", "Undo Approved"))
                await WriteAsync("unmark_approved", new { item.Serial }, $"{item.Serial} is pending again");
        })));
    }

    private TextBox Field(string label, string value)
    {
        var input = new TextBox { Text = value, Watermark = label };
        Avalonia.Automation.AutomationProperties.SetName(input, label);
        body.Children.Add(new StackPanel { Spacing = 4, Children = { ViewParts.Text(label, 12), input } });
        return input;
    }

    private async Task<bool> WriteAsync(string method, object parameters, string message)
    {
        if (Working || !model.CanUseWorkspace) return false;
        Working = true;
        body.IsEnabled = false;
        FilingControls.ShowText(error, null);
        try { await model.EngineAsync<Ignored>(method, parameters); }
        catch (Exception ex) { FilingControls.ShowText(error, ex.Message); return false; }
        finally
        {
            Working = false;
            body.IsEnabled = true;
        }
        model.DidWrite(message);
        return true;
    }
}
