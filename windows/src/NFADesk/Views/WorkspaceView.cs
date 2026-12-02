using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using NFADesk.Core;
using NFADesk.ViewModels;
using static NFADesk.Views.LibraryParts;

namespace NFADesk.Views;

public sealed class WorkspaceView : UserControl
{
    private readonly MainViewModel model;
    private readonly TextBlock subtitle = Secondary("");
    private readonly TextBlock sessionStatus = Secondary("", 12);
    private readonly TextBlock workflow = Secondary("", 12);
    private readonly TextBlock shortcut = Secondary("", 11);
    private readonly TextBlock error = ViewParts.Text(null);
    private readonly Button interrupt;
    private readonly Button force;
    private readonly Button copy;
    private readonly StackPanel actions;
    private readonly MenuItem classic;
    private readonly GuiSessionView gui;
    private readonly Border sessionHost;
    private readonly StackPanel idle;

    public WorkspaceView(MainViewModel model, Func<Task> forceQuit)
    {
        this.model = model;
        interrupt = ViewParts.Button("Interrupt", model.Interrupt);
        ToolTip.SetTip(interrupt, "Send Ctrl-C so the helper can clean up its session");
        force = new Button { Content = "Force quit…" };
        force.Click += async (_, _) => await forceQuit();
        var title = Across(new StackPanel
        {
            Spacing = 5, Children = { ViewParts.Text("Workspace", 30, true), subtitle }
        }, ViewParts.Row(sessionStatus, interrupt, force));
        DockPanel.SetDock(title, Dock.Top);
        title.Margin = new Thickness(0, 0, 0, 16);

        classic = new MenuItem { Header = "Use the classic terminal", ToggleType = MenuItemToggleType.CheckBox };
        classic.Click += (_, _) => model.ClassicTerminal = classic.IsChecked;
        var more = new Button
        {
            Content = "More",
            Flyout = new MenuFlyout
            {
                Items =
                {
                    ViewParts.MenuItem("File queued items", () => model.OpenFiling()),
                    ViewParts.MenuItem("Practice run", () => model.OpenBrowserJob(BrowserJobMode.Practice)),
                    ViewParts.MenuItem("Check approvals", () => model.OpenBrowserJob(BrowserJobMode.Approvals)),
                    ViewParts.MenuItem("Make CLEO packets", () => model.OpenBrowserJob(BrowserJobMode.CleoPackets)),
                    ViewParts.MenuItem("Advanced…", () => model.ShowAdvanced = true),
                    ViewParts.MenuItem("Export inventory", () => _ = model.ExportInventoryAsync()),
                    ViewParts.MenuItem("Back up records", () => _ = model.BackUpAsync()),
                    new Separator(),
                    ViewParts.MenuItem("Install / repair dependencies", () => _ = model.InstallForSetupAsync()),
                    new Separator(), classic
                }
            }
        };
        actions = ViewParts.Row(
            ViewParts.Button("eForms menu", () => _ = model.StartAsync(Workflow.Menu), true),
            ViewParts.Button("Settings", () => model.ShowSettings = true),
            ViewParts.Button("Check setup", () => model.ShowSetup = true), more);
        var toolbar = Across(actions, workflow);
        DockPanel.SetDock(toolbar, Dock.Top);
        toolbar.Margin = new Thickness(0, 0, 0, 16);

        error.Foreground = Brushes.IndianRed;
        DockPanel.SetDock(error, Dock.Top);
        error.Margin = new Thickness(0, 0, 0, 10);
        copy = new Button { Content = "Copy transcript" };
        copy.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                try { await clipboard.SetTextAsync(model.Gui.Transcript); }
                catch (Exception ex) { model.Error = ex.Message; }
            }
        };
        var footer = Across(shortcut, copy);
        DockPanel.SetDock(footer, Dock.Bottom);
        footer.Margin = new Thickness(0, 16, 0, 0);

        gui = new GuiSessionView(model.Gui);
        idle = new StackPanel
        {
            Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "▤", FontSize = 32, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Brushes.SlateBlue },
                Centered(ViewParts.Text("Choose a workflow to get started", 16, true)),
                Centered(Secondary("Start with the eForms menu. Each question appears here as buttons and fields."))
            }
        };
        sessionHost = new Border
        {
            CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), ClipToBounds = true,
            BorderBrush = new SolidColorBrush(Colors.Gray, 0.3),
            Child = new Grid { Children = { gui, idle } }
        };
        Content = new DockPanel
        {
            Margin = new Thickness(28),
            Children = { title, toolbar, error, footer, sessionHost }
        };
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape || e.KeyModifiers != KeyModifiers.None ||
                model.Gui.Prompt is not { Secret: false, Kind: not BridgePrompt.PromptKind.Pause } prompt) return;
            PromptCard.Cancel(prompt, model.Gui);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        model.PropertyChanged += ModelChanged;
        model.Gui.PropertyChanged += SessionChanged;
        model.SetupInstaller.PropertyChanged += SessionChanged;
        Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        model.PropertyChanged -= ModelChanged;
        model.Gui.PropertyChanged -= SessionChanged;
        model.SetupInstaller.PropertyChanged -= SessionChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.CanSetUp) or nameof(MainViewModel.Workspace) or
            nameof(MainViewModel.Running) or nameof(MainViewModel.UsingTerminal) or nameof(MainViewModel.ClassicTerminal) or
            nameof(MainViewModel.Workflow) or nameof(MainViewModel.ExitCode) or nameof(MainViewModel.Error) or
            nameof(MainViewModel.StoppingSession)) Update();
    }

    private void SessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HelperSession.StopRequested) or nameof(HelperSession.CanForceQuit)) Update();
    }

    private void Update()
    {
        var terminal = model.Workflow is null ? model.ClassicTerminal : model.UsingTerminal;
        subtitle.Text = terminal ? "The original helper, in its terminal." : "The helper's questions, as native controls.";
        classic.IsChecked = model.ClassicTerminal;
        actions.IsEnabled = model.CanSetUp && model.Workspace is not null;
        sessionStatus.Text = model.Running
            ? model.StoppingSession?.CanForceQuit == true ? "Still stopping…" :
                model.StoppingSession?.StopRequested == true ? "Stopping…" : "Session active"
            : model.ExitCode is { } code ? code == 0 ? "Completed" : "Session ended" : "";
        interrupt.IsVisible = model.Running;
        interrupt.IsEnabled = model.StoppingSession?.StopRequested != true;
        force.IsVisible = model.Running && model.StoppingSession?.CanForceQuit == true;
        workflow.Text = model.Workflow?.Title() ?? "Ready";
        error.Text = model.Error;
        error.IsVisible = model.Error is not null;
        gui.IsVisible = model.Workflow is not null && !model.UsingTerminal && model.Workflow != Workflow.Install;
        idle.IsVisible = model.Workflow is null;
        sessionHost.IsVisible = gui.IsVisible || idle.IsVisible;
        shortcut.Text = terminal ? "↑ ↓ navigate · Return select · Ctrl-C interrupt · Your login, email code, and PIN stay in the browser."
            : "↑ ↓ or 1–9 pick · Return confirms · Esc cancels the question · Your login, email code, and PIN stay in the browser.";
        copy.IsVisible = gui.IsVisible;
    }

    private static TextBlock Centered(TextBlock text)
    {
        text.TextAlignment = TextAlignment.Center;
        return text;
    }
}
