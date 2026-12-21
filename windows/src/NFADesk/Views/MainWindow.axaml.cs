using System.ComponentModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using FluentAvalonia.UI.Controls;
using NFADesk.Core;
using NFADesk.ViewModels;

namespace NFADesk.Views;

public sealed partial class MainWindow : Window
{
    private readonly MainViewModel model;
    internal static string ThisComputer => OperatingSystem.IsWindows() ? "this PC" : "this Mac";
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly Dictionary<Section, NavigationViewItem> navigation = [];
    private readonly Dictionary<string, MenuItem> overflow = [];
    private readonly Dictionary<Section, Control> pages;
    private readonly WelcomeView welcome;
    private HelperSession? observedSession;
    private Window? sheet;
    private Window? previewWindow;
    private Window? workspaceWindow;
    private bool showingCloseGuard;
    private bool settingsStartAdvanced;
    private object? currentFullPage;

    public MainWindow() : this(new MainViewModel()) { }

    public MainWindow(MainViewModel model)
    {
        this.model = model;
        AvaloniaXamlLoader.Load(this);
        DataContext = model;
        if (OperatingSystem.IsWindows())
        {
            Background = Brushes.Transparent;
            TransparencyLevelHint = [WindowTransparencyLevel.Mica, WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.None];
        }
        BuildOverflow();
        var board = new BoardView(model);
        var selectionBar = board.FindControl<Border>("SelectionBar")!;
        selectionBar.PropertyChanged += (_, args) =>
        {
            if (args.Property == IsVisibleProperty)
                Button("AddItems").Classes.Set("accent", !selectionBar.IsVisible);
        };
        pages = new()
        {
            [Section.Inventory] = board,
            [Section.Approvals] = new ApprovalsPage(model, CreatePageOverflow()),
            [Section.CleoPackets] = new CleoPacketsPage(model, CreatePageOverflow()),
            [Section.Presets] = new PresetsPage(model, CreatePageOverflow()),
            [Section.Documents] = new DocumentsPage(model, CreatePageOverflow())
        };
        welcome = new WelcomeView(model);
        model.PickWorkspace = PickWorkspaceAsync;
        BuildNavigation();
        AddMenuAccessKeys();

        Button("CheckApprovals").Click += (_, _) => model.OpenBrowserJob(BrowserJobMode.Approvals);
        Button("AddItems").Flyout = AddItemsFlyout(model);
        Button("DismissError").Click += (_, _) => { model.Error = null; model.SetupDraftError = null; };
        Button("ContinueSetup").Click += (_, _) =>
        {
            var issue = model.SetupChecks.FirstOrDefault(check => check.Level != "ok");
            var step = issue is null ? (SetupStep?)null : SetupSteps.Fixing(issue.Label + " " + issue.Detail);
            model.OpenSetup(step);
        };
        Button("ForceQuit").Click += async (_, _) => await OfferForceQuitAsync();
        Opened += async (_, _) =>
        {
            if (model.MigrationNotice is { } message)
                await ViewParts.ConfirmAsync(this, "Records copied", message, "OK");
            await Task.WhenAll(model.RefreshAsync(), model.LoadOverviewAsync());
        };
        Activated += (_, _) =>
        {
            if (!model.CanSetUp) return;
            _ = model.RefreshAsync();
            _ = model.LoadOverviewAsync();
        };
        refreshTimer.Tick += (_, _) =>
        {
            if (IsActive && model.CanSetUp) _ = model.RefreshAsync();
        };
        refreshTimer.Start();
        Closed += (_, _) => refreshTimer.Stop();
        Closing += (_, args) => args.Cancel = !CanClose();
        model.PropertyChanged += HandleModelChanged;
        UpdateChrome();
    }

    private T Get<T>(string name) where T : Control => this.FindControl<T>(name)!;
    private Button Button(string name) => Get<Button>(name);
    private MenuItem Menu(string name) => overflow[name];
    private void Text(string name, string? value) => Get<TextBlock>(name).Text = value;
    private void Show(string name, bool visible) => Get<Control>(name).IsVisible = visible;

    private void BuildNavigation()
    {
        var nav = Get<NavigationView>("Library");
        nav.TemplateApplied += (_, args) =>
        {
            // The stock left-pane template places custom metadata above the footer items.
            if (args.NameScope.Find<ContentControl>("FooterContentBorder") is { } metadata &&
                args.NameScope.Find<ScrollViewer>("FooterItemsScrollViewer") is { } links)
            {
                Grid.SetRow(metadata, 3);
                Grid.SetRow(links, 2);
            }
        };
        var icons = new (Section Section, Symbol Icon)[]
        {
            (Section.Inventory, Symbol.AllApps), (Section.Approvals, Symbol.Checkmark),
            (Section.CleoPackets, Symbol.Mail), (Section.Presets, Symbol.Library),
            (Section.Documents, Symbol.Document)
        };
        foreach (var (section, icon) in icons)
        {
            var item = new NavigationViewItem { Content = section.Title(), Tag = section, IconSource = new SymbolIconSource { Symbol = icon } };
            navigation.Add(section, item);
            nav.MenuItems.Add(item);
        }

        nav.ItemInvoked += (_, args) =>
        {
            if (args.InvokedItemContainer is not NavigationViewItem item) return;
            if (item.Tag is Section section) model.Section = section;
            else if (item.Name == "SidebarSettings") model.ShowSettings = true;
            else if (item.Name == "SidebarPhone") model.ShowPhone = true;
        };
    }

    private void BuildOverflow()
    {
        var menu = new MenuFlyout();
        Button("More").Flyout = menu;
        void Add(string name, string title, Action? action = null, Key key = Key.None,
            KeyModifiers modifiers = KeyModifiers.Control, ICommand? command = null)
        {
            var item = action is null ? new MenuItem { Header = title, Command = command } : ViewParts.MenuItem(title, action);
            item.Name = name;
            if (key != Key.None)
            {
                var gesture = new KeyGesture(key, modifiers);
                item.InputGesture = gesture;
                KeyBindings.Add(new KeyBinding
                {
                    Gesture = gesture,
                    Command = new RelayCommand(() =>
                    {
                        if (command is null) action!();
                        else command.Execute(null);
                    }, () => item.IsEnabled && (command?.CanExecute(null) ?? true))
                });
            }
            overflow.Add(name, item);
            menu.Items.Add(item);
        }

        Add("ChooseProject", "Choose Project Folder…", key: Key.O, command: model.ChooseWorkspaceCommand);
        Add("ShowProject", OperatingSystem.IsWindows() ? "Show Project in File Explorer" : "Show Project in Finder",
            key: Key.O, modifiers: KeyModifiers.Control | KeyModifiers.Shift, command: model.RevealCommand);
        Add("RefreshInventory", "Refresh Inventory", key: Key.R, command: model.RefreshCommand);
        Add("Export", "Export", command: model.ExportInventoryCommand);
        menu.Items.Add(new Separator());
        Add("SetUp", "Set Up NFA Desk…", command: model.OpenSetupWizardCommand);
        Add("Add", "Add Items…", () => model.ShowAdd = true, Key.N);
        Add("Check", "Check Setup…", () => model.ShowSetup = true);
        Add("CheckApprovalsMenu", "Check approvals", () => model.OpenBrowserJob(BrowserJobMode.Approvals));
        Add("FileQueued", "File Queued Items…", () => model.OpenFiling());
        Add("InterruptSession", "Interrupt Session", command: model.InterruptCommand);
        menu.Items.Add(new Separator());
        Add("Advanced", "Advanced…", () => model.ShowAdvanced = true);
        Add("BackUp", "Back up records", () => _ = model.BackUpAsync());
        Add("Install", "Install / repair dependencies", () => _ = model.InstallForSetupAsync());

        // Settings requires a ready workspace. Recovery commands also need an entry point before setup.
        var recovery = new MenuItem { Name = "Recovery", Header = "Advanced" };
        foreach (var command in DebugActions(model))
        {
            var item = ViewParts.MenuItem(command.Title, command.Action);
            item.Name = command.Name;
            recovery.Items.Add(item);
            overflow.Add(command.Name, item);
        }
        menu.Items.Add(recovery);
        overflow.Add("Recovery", recovery);
    }

    private void AddMenuAccessKeys()
    {
        void OpenOverflow()
        {
            var anchor = this.GetVisualDescendants().OfType<Button>().FirstOrDefault(button =>
                button.IsEffectivelyVisible && ReferenceEquals(button.Flyout, Button("More").Flyout));
            if (anchor is not null) anchor.Flyout!.ShowAt(anchor);
        }

        void Bind(Key key, Action action) => KeyBindings.Add(new KeyBinding
        {
            Gesture = new KeyGesture(key, KeyModifiers.Alt), Command = new RelayCommand(action)
        });
        Bind(Key.F, OpenOverflow);
        Bind(Key.W, OpenOverflow);
        Bind(Key.D, () =>
        {
            if (!model.CanUseWorkspace) { OpenOverflow(); return; }
            settingsStartAdvanced = true;
            model.ShowSettings = true;
        });
    }

    private Button CreatePageOverflow() => new()
    {
        Content = "…", Flyout = Button("More").Flyout,
        [AutomationProperties.NameProperty] = "More page actions"
    };

    internal static (string Name, string Title, Action Action)[] DebugActions(MainViewModel model) =>
    [
        ("UseAnotherHelper", "Use another helper folder…", () => model.ChooseWorkspaceCommand.Execute(null)),
        ("UseBuiltInHelper", "Use built-in helper", () => model.UseBuiltInHelperCommand.Execute(null)),
        ("ShowRunLogs", "Show run logs", () => model.ShowRunLogsCommand.Execute(null)),
        ("OpenLastRunLog", "Open last run log", () => model.OpenLastRunLogCommand.Execute(null)),
        ("OpenCrashLog", "Open crash log", () => model.OpenCrashLogCommand.Execute(null)),
        ("PreviewRun", "Preview run screen (sample data)", () => model.ShowRunPreview = true),
        ("Classic", "Classic helper (terminal)…", () => { model.ClassicTerminal = true; model.ShowClassicHelper = true; })
    ];

    internal static MenuFlyout AddItemsFlyout(MainViewModel model) => new()
    {
        Items =
        {
            ViewParts.MenuItem("Suppressor…", () => model.ShowAdd = true),
            ViewParts.MenuItem("From a preset…", () => { model.PresetPreselect = null; model.ShowPresets = true; }),
            ViewParts.MenuItem("SBR / SBS / AOW…", () => model.ShowNfaAdd = true)
        }
    };

    private async Task<string?> PickWorkspaceAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose your eforms-form1 folder", AllowMultiple = false
        });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    private void HandleModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(MainViewModel.ShowAdd) when model.ShowAdd:
                ShowSheet("Add items", new AddItemSheet(model), () => model.ShowAdd = false); break;
            case nameof(MainViewModel.ShowPresets) when model.ShowPresets:
                ShowSheet("Add from a preset", new PresetSheet(model), () => model.ShowPresets = false); break;
            case nameof(MainViewModel.ShowNfaAdd) when model.ShowNfaAdd:
                ShowSheet("Add an SBR, SBS or AOW", new NfaAddSheet(model), () => model.ShowNfaAdd = false); break;
            case nameof(MainViewModel.ShowSetup) when model.ShowSetup:
                ShowSheet("Check setup", new SetupCheckSheet(model), () => model.ShowSetup = false); break;
            case nameof(MainViewModel.ShowFiling) when model.ShowFiling:
                ShowSheet(model.FilingForce ? "Re-file" : "File queued items", new FilingWizard(model), () => model.ShowFiling = false); break;
            case nameof(MainViewModel.ShowResolve) when model.ShowResolve:
                ShowSheet("Resolve pending items", new ResolveSheet(model), () => model.ShowResolve = false); break;
            case nameof(MainViewModel.BrowserJob) when model.BrowserJob is { } mode:
                ShowBrowserJobSheet(mode);
                break;
            case nameof(MainViewModel.ShowSettings) when model.ShowSettings:
                var startAdvanced = settingsStartAdvanced;
                settingsStartAdvanced = false;
                ShowSheet("Settings", new SettingsView(model, startAdvanced), () => model.ShowSettings = false); break;
            case nameof(MainViewModel.ShowAdvanced) when model.ShowAdvanced:
                ShowSheet("Advanced", new AdvancedSheet(model), () => model.ShowAdvanced = false); break;
            case nameof(MainViewModel.ShowPhone) when model.ShowPhone:
                ShowSheet("Your inventory on your phone", new PhoneSheet(model), () => model.ShowPhone = false); break;
            case nameof(MainViewModel.ShowRunPreview) when model.ShowRunPreview:
                ShowPreview(); break;
            case nameof(MainViewModel.ShowClassicHelper) when model.ShowClassicHelper:
                ShowWorkspaceWindow(); break;
            case nameof(MainViewModel.Search) or nameof(MainViewModel.Filter) or nameof(MainViewModel.VisibleItems)
                or nameof(MainViewModel.Selected) or nameof(MainViewModel.Overview):
                break;
            default: UpdateChrome(); break;
        }
    }

    private void ShowSheet(string title, Control content, Action dismissed)
    {
        if (sheet is not null) { dismissed(); return; }
        if (content is FilingSheet filing) { ShowFilingSheet(title, filing, dismissed); return; }
        var window = new Window
        {
            Title = title, Width = 700, Height = 520, MinWidth = 360, MinHeight = 240, DataContext = model,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var close = ViewParts.Button("Close", window.Close);
        close.IsCancel = true;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(16);
        DockPanel.SetDock(close, Dock.Bottom);
        if (content is SettingsView settings)
        {
            window.Content = settings;
            settings.ConfigureHost(window);
        }
        else if (content is PhoneSheet phone)
        {
            window.Content = phone;
            phone.ConfigureHost(window);
        }
        else window.Content = new DockPanel { Children = { close, content } };
        sheet = window;
        window.Closed += (_, _) => { sheet = null; dismissed(); };
        _ = window.ShowDialog(this);
    }

    private void ShowPreview()
    {
        if (previewWindow is not null) { previewWindow.Activate(); return; }
        var window = new Window
        {
            Title = "Run preview · sample data", Width = 1280, Height = 820, MinWidth = 1060, MinHeight = 700,
            Content = new RunPreview()
        };
        previewWindow = window;
        window.Closed += (_, _) => { previewWindow = null; model.ShowRunPreview = false; };
        window.Show(this);
    }

    private void ShowWorkspaceWindow()
    {
        if (workspaceWindow is not null) { workspaceWindow.Activate(); return; }
        var window = new Window
        {
            Title = "Classic helper", Width = 940, Height = 670, MinWidth = 900, MinHeight = 650, DataContext = model
        };
        window.Content = new WorkspaceView(model, () => OfferForceQuitAsync(window));
        window.Closing += (_, args) => { if (model.Running) args.Cancel = !CanClose(window); };
        workspaceWindow = window;
        window.Closed += (_, _) =>
        {
            workspaceWindow = null;
            model.ShowClassicHelper = false;
        };
        window.Show(this);
    }

    private void UpdateChrome()
    {
        var items = model.Snapshot.Items;
        foreach (var (section, item) in navigation)
        {
            var count = section switch
            {
                Section.Inventory => items.Length,
                Section.Approvals => items.Count(item => item.Status == "approved" && !item.Built),
                Section.CleoPackets => items.Count(item => item.Status == "filed"),
                _ => (int?)null
            };
            if (count is int number)
            {
                item.InfoBadge ??= new InfoBadge { Classes = { "sidebar-count" } };
                item.InfoBadge.Value = number;
            }
        }

        var name = model.TrustName.Length == 0 ? "Your workspace" : model.TrustName;
        Text("WorkspaceName", name);
        Text("WorkspaceStorage", model.Snapshot.Remote ? "Server snapshot" : $"Stored on {ThisComputer}");
        Get<NavigationView>("Library").SelectedItem = navigation[model.Section];
        var inventory = model.Section == Section.Inventory;
        Show("PageToolbar", inventory);
        Get<ContentControl>("Page").Content = pages[model.Section];
        Get<InfoBar>("NoticeBanner").IsOpen = model.ActiveRun is null && model.Notice is not null;
        var error = model.SetupDraftError ?? model.Error;
        Get<SelectableTextBlock>("ErrorText").Text = error;
        Get<InfoBar>("ErrorBanner").IsOpen = model.ActiveRun is null && error is not null;
        var setup = Get<InfoBar>("SetupBanner");
        var needsFix = model.Snapshot.Configured && model.SetupChecks.Any(c => c.Level != "ok");
        setup.Title = model.SetupBanner;
        setup.Message = $"Your progress is saved on {ThisComputer}.";
        setup.Severity = needsFix ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
        setup.IsOpen = setup.Title is not null;
        Button("ContinueSetup").Content = needsFix ? "Fix" : "Continue setup";
        Button("ContinueSetup").IsEnabled = model.CanSetUp;

        var canUse = model.CanUseWorkspace;
        foreach (var item in new[] { "Add", "Check", "FileQueued", "CheckApprovalsMenu" }) Menu(item).IsEnabled = canUse;
        Menu("CheckApprovalsMenu").IsVisible = !inventory && model.Section != Section.Approvals;
        Menu("ChooseProject").IsVisible = model.ManagedFolder is null;
        Menu("ChooseProject").IsEnabled = model.ManagedFolder is null && model.CanSetUp;
        Menu("UseAnotherHelper").IsEnabled = model.CanSetUp;
        Menu("UseBuiltInHelper").IsVisible = model.UsingOtherHelper;
        Menu("UseBuiltInHelper").IsEnabled = model.CanSetUp;
        Menu("ShowProject").IsEnabled = model.Workspace is not null;
        Menu("RefreshInventory").IsEnabled = canUse && !model.Loading;
        Menu("Export").IsVisible = inventory;
        Menu("Export").IsEnabled = canUse;
        Menu("SetUp").IsEnabled = model.CanSetUp;
        Menu("InterruptSession").IsEnabled = model.Running;
        Menu("Classic").IsEnabled = canUse;
        Menu("Recovery").IsVisible = !canUse;
        foreach (var item in new[] { "Advanced", "BackUp", "Install" }) Menu(item).IsVisible = inventory;
        Menu("Advanced").IsEnabled = Menu("BackUp").IsEnabled = canUse;
        Menu("Install").IsEnabled = model.CanSetUp;
        Get<NavigationViewItem>("SidebarSettings").IsEnabled = canUse;
        Get<NavigationViewItem>("SidebarPhone").IsEnabled = canUse;
        Button("AddItems").IsEnabled = Button("CheckApprovals").IsEnabled = canUse;
        Button("RefreshInventoryButton").IsEnabled = Menu("RefreshInventory").IsEnabled;
        Show("RefreshProgress", model.Loading);
        UpdatePage();
        UpdateSessionStrip();
    }

    private void UpdatePage()
    {
        object? page = model.ActiveRun ?? (object?)(
            model.ShowSetupWizard ? (typeof(SetupWizardView), model.Workspace) :
            model.InstallingInMain ? welcome : null);
        Show("Library", page is null);
        Show("FullPage", page is not null);
        if (Equals(currentFullPage, page)) return;
        currentFullPage = page;
        Get<ContentControl>("FullPage").Content = page switch
        {
            ActiveRun run => CreateRunView(run),
            WelcomeView view => view,
            not null => new SetupWizardView(model),
            _ => null
        };
    }

    private void UpdateSessionStrip()
    {
        var session = model.ActiveRun is null ? model.StoppingSession : null;
        if (!ReferenceEquals(observedSession, session))
        {
            if (observedSession is not null) observedSession.PropertyChanged -= SessionChanged;
            observedSession = session;
            if (session is not null) session.PropertyChanged += SessionChanged;
        }
        Show("SessionBar", session is not null);
        if (session is null) return;
        Text("SessionStatus", session.ProcessError ?? (session.CanForceQuit ? "Still stopping…" :
            session.StopRequested && session.Running ? "Stopping…" : session.Running ?
            model.ActiveRun?.Kind.Title() ?? "Session active" : "Finished"));
        Button("StopSession").Content = model.ActiveRun is null ? "Interrupt" : "Stop";
        Button("StopSession").IsEnabled = !session.StopRequested;
        Show("StopSession", session.Running);
        Show("ForceQuit", session.CanForceQuit);
        Show("DoneRun", model.ActiveRun is not null && !session.Running);
    }

    private void SessionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(HelperSession.Running) or nameof(HelperSession.StopRequested)
            or nameof(HelperSession.CanForceQuit) or nameof(HelperSession.ProcessError)) UpdateSessionStrip();
    }

    private async Task OfferForceQuitAsync(Window? owner = null)
    {
        if (model.StoppingSession is not { CanForceQuit: true } session) return;
        if (await ViewParts.ConfirmAsync(owner ?? this, "Still stopping…", "If you force quit, eForms may still be logged in.",
            "Keep waiting", "Force quit")) session.ForceQuit();
    }

    internal bool CanClose(Window? owner = null)
    {
        if (Get<ContentControl>("FullPage").Content is SetupWizardView { Working: true }) return false;
        if (!model.PersistSetupDraft()) return false;
        var browser = model.ActiveRun?.Job.Running == true;
        if (!browser && !model.Running && !model.PhoneServer.Running) return true;
        if (!showingCloseGuard)
            Dispatcher.UIThread.Post(() => _ = ShowCloseGuardAsync(owner ?? this, browser));
        return false;
    }

    private async Task ShowCloseGuardAsync(Window owner, bool browser)
    {
        if (showingCloseGuard) return;
        showingCloseGuard = true;
        try
        {
            if (browser)
                await ViewParts.ConfirmAsync(owner, "A browser run is still active",
                    "Use Stop in the run window and wait for the helper to log out before closing.", "Return to Run");
            else if (await ViewParts.ConfirmAsync(owner, "A session is still running",
                "Finish the session in Workspace, or interrupt it and wait for it to end before closing the app.",
                "Return to Session", "Interrupt Session"))
                model.Interrupt();
        }
        finally { showingCloseGuard = false; }
    }
}
