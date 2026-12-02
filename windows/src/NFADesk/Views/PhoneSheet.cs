using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NFADesk.Core;
using NFADesk.ViewModels;
using static NFADesk.Views.SettingsFields;

namespace NFADesk.Views;

public sealed class PhoneSheet : UserControl
{
    private readonly MainViewModel model;
    private readonly PhoneServer server;
    private readonly StackPanel details = Stack();
    private readonly StackPanel events = Stack();
    private readonly SelectableTextBlock error = Selectable(null, Brushes.IndianRed);
    private readonly SelectableTextBlock link = Selectable(null);
    private readonly TextBlock scan = ViewParts.Text("");
    private readonly PhoneQrView qr = new() { Width = 220, Height = 220 };
    private readonly Control ready;
    private readonly Control starting;
    private readonly Button stop;
    private readonly Button force;
    private bool stopping;
    private bool canClose;

    public PhoneSheet(MainViewModel model)
    {
        this.model = model;
        server = model.PhoneServer;
        link.FontFamily = FontFamily.Parse("monospace");
        AutomationProperties.SetName(qr, "QR code for the phone link");
        DockPanel.SetDock(qr, Dock.Left);
        qr.Margin = new Thickness(0, 0, 20, 0);
        ready = new DockPanel
        {
            Children =
            {
                qr, Stack(scan, link, AsyncButton("Copy link", CopyAsync),
                    Note("Your phone must be on the same Wi-Fi. The page can mark approved suppressors built (or clear that); everything else is view only. The link stops working when you close this."),
                    Note("Safari: Share > Add to Home Screen. If nothing loads, allow Python through the firewall."))
            }
        };
        starting = Stack(Note("Starting…"), new ProgressBar { IsIndeterminate = true, Width = 80, HorizontalAlignment = HorizontalAlignment.Left });
        details.Children.AddRange([starting, ready, events, error]);
        stop = AsyncButton("Stop sharing", StopAsync);
        stop.IsCancel = true;
        force = AsyncButton("Force quit…", ForceQuitAsync);
        var footer = ViewParts.Row(force, stop);
        footer.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(footer, Dock.Bottom);
        var title = ViewParts.Text("Your inventory on your phone", 22, true);
        title.Margin = new Thickness(0, 0, 0, 16);
        DockPanel.SetDock(title, Dock.Top);
        Content = new DockPanel
        {
            Margin = new Thickness(24), Children = { title, footer, new ScrollViewer { Content = details } }
        };
        Update();
    }

    internal void ConfigureHost(Window window)
    {
        window.Width = 640;
        window.Height = 450;
        window.MinWidth = 560;
        window.MinHeight = 420;
        window.Opened += (_, _) =>
        {
            server.PropertyChanged += ServerChanged;
            if (model.Workspace is { } workspace) server.Start(workspace);
            Update();
        };
        window.Closing += (_, args) => args.Cancel |= !canClose;
        window.Closed += (_, _) =>
        {
            server.PropertyChanged -= ServerChanged;
            server.Stop();
        };
    }

    private void ServerChanged(object? sender, PropertyChangedEventArgs args) => Update();

    private void Update()
    {
        var available = !stopping && server.Link.Length > 0;
        ready.IsVisible = available;
        link.Text = available ? server.Link : "";
        qr.IsVisible = server.Qr is not null;
        qr.Code = server.Qr;
        qr.InvalidateVisual();
        scan.Text = server.Qr is null ? "Open on your phone:" : "Scan it with your phone's camera, or open:";
        starting.IsVisible = !available && !stopping && server.Error is null && server.Running;
        error.Text = server.Error ?? server.ProcessError;
        error.IsVisible = error.Text is not null;
        force.IsVisible = stopping && server.CanForceQuit;
        stop.Content = stopping ? server.CanForceQuit ? "Still stopping…" : "Stopping…" : "Stop sharing";
        stop.IsEnabled = !stopping;
        events.Children.Clear();
        foreach (var item in server.Events) events.Children.Add(ViewParts.Text(item, 13));
    }

    private async Task CopyAsync()
    {
        if (server.Link.Length == 0 || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        try { await clipboard.SetTextAsync(server.Link); }
        catch (Exception ex)
        {
            error.Text = ex.Message;
            error.IsVisible = true;
        }
    }

    private async Task StopAsync()
    {
        if (stopping) return;
        stopping = true;
        server.Stop();
        Update();
        if (server.Completion is { } completion) await completion;
        canClose = true;
        _ = model.RefreshInventoryAsync();
        (TopLevel.GetTopLevel(this) as Window)?.Close();
    }

    private async Task ForceQuitAsync()
    {
        if (!server.CanForceQuit || TopLevel.GetTopLevel(this) is not Window window) return;
        if (await ViewParts.ConfirmAsync(window, "Still stopping…", "Force quit the phone page?",
            "Keep waiting", "Force quit")) server.ForceQuit();
    }

    private sealed class PhoneQrView : Control
    {
        public PhoneQr? Code { get; set; }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if (Code is not { } code) return;
            const int border = 4;
            var size = Math.Min(Bounds.Width, Bounds.Height);
            var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            var cell = Math.Floor(size * scale / (code.Size + 2 * border)) / scale;
            var edge = cell * (code.Size + 2 * border);
            var left = Math.Round((Bounds.Width - edge) * scale / 2) / scale;
            var top = Math.Round((Bounds.Height - edge) * scale / 2) / scale;
            context.FillRectangle(Brushes.White, new Rect(left, top, edge, edge));
            for (var y = 0; y < code.Size; y++)
                for (var x = 0; x < code.Size; x++)
                    if (code.IsDark(x, y))
                        context.FillRectangle(Brushes.Black, new Rect(left + (x + border) * cell,
                            top + (y + border) * cell, cell, cell));
        }
    }
}
