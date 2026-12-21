using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NFADesk.Core;

namespace NFADesk.ViewModels;

public enum BrowserJobMode { Practice, Approvals, CleoPackets }

public sealed partial class MainViewModel : ObservableObject
{
    public static Uri HelperDownloadUrl { get; } = new("https://github.com/SK360/eforms-form1");

    private readonly AppSettingsStore settingsStore;
    private readonly SetupDraftStore setupStore;
    private readonly Platform platform;
    private Task? refreshTask;
    private string? persistedWorkspace;
    private string? helperFolder;
    private int workspaceGeneration;
    private int setupCheckGeneration;
    private bool setupDeferred;
    private bool checkingSetup;
    private CancellationTokenSource? noticeDelay;

    public GuiSession Gui { get; } = new();
    public SetupInstaller SetupInstaller { get; }
    public PhoneServer PhoneServer { get; }
    public Func<Task<string?>>? PickWorkspace { get; set; }

    [ObservableProperty] private Section section = Section.Inventory;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Ready), nameof(CanUseWorkspace), nameof(UsingOtherHelper))]
    private string? workspace;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SetupBanner), nameof(VisibleItems))]
    private Snapshot snapshot = new();
    [ObservableProperty] private bool loading;
    [ObservableProperty] private string? error;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanUseWorkspace), nameof(CanSetUp), nameof(StoppingSession))]
    private bool running;
    [ObservableProperty] private Workflow? workflow;
    [ObservableProperty] private int? exitCode;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VisibleItems))]
    private string search = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VisibleItems))]
    private string filter = "All";
    [ObservableProperty] private string? selected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StoppingSession))]
    private bool installingInMain;
    [ObservableProperty] private bool showClassicHelper;
    [ObservableProperty] private string trustName = "";
    [ObservableProperty] private DateTimeOffset? lastRefreshed;
    [ObservableProperty] private EngineOverview? overview;
    [ObservableProperty] private bool showPresets;
    [ObservableProperty] private bool showFiling;
    [ObservableProperty] private bool showResolve;
    [ObservableProperty] private IReadOnlyList<string> filingPreselect = [];
    [ObservableProperty] private BrowserJobMode? browserJob;
    [ObservableProperty] private bool showSettings;
    [ObservableProperty] private bool filingForce;
    [ObservableProperty] private bool showAdvanced;
    [ObservableProperty] private bool showNfaAdd;
    [ObservableProperty] private bool showPhone;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanUseWorkspace), nameof(CanSetUp), nameof(StoppingSession))]
    private ActiveRun? activeRun;
    [ObservableProperty] private IReadOnlyList<string> jobPreselect = [];
    [ObservableProperty] private string? presetPreselect;
    [ObservableProperty] private ApprovalsReport? lastApprovals;
    [ObservableProperty] private DateTimeOffset? lastApprovalsAt;
    [ObservableProperty] private IReadOnlySet<string> lastApprovalsBaseline = new HashSet<string>();
    [ObservableProperty] private bool showAdd;
    [ObservableProperty] private bool showSetup;
    [ObservableProperty] private bool showRunPreview;
    [ObservableProperty] private string? notice;
    [ObservableProperty] private bool classicTerminal;
    [ObservableProperty] private bool usingTerminal;
    [ObservableProperty] private bool showSetupWizard;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SetupBanner))]
    private SetupDraft setupDraft = new();
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SetupBanner))]
    private IReadOnlyList<SetupCheck> setupChecks = [];
    [ObservableProperty] private string? setupDraftError;

    public bool Ready => Workspace is { } folder && platform.IsReady(folder);
    public string? ManagedFolder { get; }
    public string? MigrationNotice { get; }
    public bool CanSetUp => !Running && ActiveRun is null;
    public bool CanUseWorkspace => CanSetUp && Ready;
    public HelperSession? StoppingSession => ActiveRun?.Job ?? (HelperSession?)(
        Running ? InstallingInMain ? SetupInstaller : Gui : PhoneServer.Running ? PhoneServer : null);
    public string? SetupBanner => SetupDraft.Banner(
        SetupDraft.Settings is not null || SetupDraft.Done.Count > 0 ? SetupDraft : null, Snapshot.Configured, SetupChecks);

    public IEnumerable<InventoryItem> VisibleItems => Snapshot.Items.Where(item =>
        (item.Matches(Search) || item.DisplayModel.Contains(Search, StringComparison.CurrentCultureIgnoreCase)) &&
        (Filter == "All" || item.PipelineStatus == Filter));

    public MainViewModel(Platform? platform = null, string? environmentOverride = null, string? executableDirectory = null)
    {
        this.platform = platform ?? Platform.Current;
        settingsStore = new AppSettingsStore(this.platform.SettingsPath);
        setupStore = new SetupDraftStore(this.platform.SetupDirectory);
        SetupInstaller = new SetupInstaller(this.platform);
        PhoneServer = new PhoneServer(this.platform);
        PhoneServer.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(HelperSession.Running)) OnPropertyChanged(nameof(StoppingSession));
        };
        Gui.Exited += SessionEnded;
        AppSettings settings;
        try { settings = settingsStore.Read(); }
        catch (Exception ex) { settings = new AppSettings(); Error = ex.Message; }
        classicTerminal = settings.ClassicTerminal;
        persistedWorkspace = settings.Workspace;
        helperFolder = settings.HelperFolder;
        var directory = executableDirectory ?? AppContext.BaseDirectory;
        var bundled = new ManagedHelper(Path.Combine(directory, "helper"), this.platform.ManagedHelperFolder);
        try
        {
            if (bundled.IsBundled)
            {
                ManagedFolder = this.platform.ManagedHelperFolder;
                var old = bundled.Prepare(() => (settings.Workspace is { } saved ? new[] { saved } : [])
                    .Concat(WorkspaceDiscovery.Nearby(directory, this.platform)));
                // A folder chosen with "Use another helper folder…" stays chosen (issue #1); otherwise the built-in copy.
                Workspace = helperFolder is { } chosen && WorkspaceDiscovery.IsWorkspace(chosen, this.platform) ? chosen : ManagedFolder;
                if (old is not null)
                    MigrationNotice = $"Your records were copied from {old}. From now on NFA Desk uses its own copy (Settings → Open data folder), so don't file from that folder's menu any more. Keep it as a backup: your photo, fingerprint or trust PDF may still be there.";
            }
            else
            {
                Workspace = WorkspaceDiscovery.Find(environmentOverride ?? Environment.GetEnvironmentVariable("EFORMS_WORKSPACE"),
                    settings.Workspace, directory, this.platform);
            }
        }
        catch (Exception ex)
        {
            ManagedFolder = this.platform.ManagedHelperFolder;
            Error = $"Could not prepare the bundled helper: {ex.Message}";
        }
        RestoreSetupDraft();
        ShowSetupWizard = Workspace is null || !Ready;
        if (Workspace is null) SetupDraft.Step = SetupStep.Helper;
        else if (!Ready) SetupDraft.Step = SetupStep.Install;
    }

    partial void OnWorkspaceChanged(string? value)
    {
        workspaceGeneration++;
        checkingSetup = false;
        LastApprovals = null;
        LastApprovalsAt = null;
        LastApprovalsBaseline = new HashSet<string>();
    }

    partial void OnClassicTerminalChanged(bool value) => SaveSettings();
    partial void OnShowSettingsChanged(bool value)
    {
        if (!value) _ = RefreshSetupChecksAsync();
    }

    private void SaveSettings()
    {
        try { settingsStore.Write(new AppSettings(persistedWorkspace, ClassicTerminal, helperFolder)); }
        catch (Exception ex) { Error = ex.Message; }
    }

    [RelayCommand]
    private async Task ChooseWorkspaceAsync()
    {
        if (ActiveRun is not null || PickWorkspace is null) return;
        if (Running) { ShowClassicHelper = !InstallingInMain; return; }
        var path = await PickWorkspace();
        if (path is null || !CanSetUp) return;
        await UseWorkspaceAsync(path);
    }

    public async Task<bool> UseWorkspaceAsync(string path)
    {
        if (!CanSetUp) return false;
        if (!WorkspaceDiscovery.IsWorkspace(path, platform))
        {
            Error = "That folder doesn't contain eforms-form1. Choose the project folder containing src/ui.py.";
            return false;
        }

        var full = Path.GetFullPath(path);
        if (ManagedFolder is { } managed)
            // The built-in copy is used unless another folder is saved here; Workspace stays the pre-bundle folder.
            helperFolder = SamePath(full, managed) ? null : full;
        else
            persistedWorkspace = full;
        return await SwitchWorkspaceAsync(full);
    }

    /// True when a bundled app is using a folder chosen with "Use another helper folder…".
    public bool UsingOtherHelper => ManagedFolder is { } managed && Workspace is { } folder && !SamePath(folder, managed);

    /// Go back to NFA Desk's own copy of the helper after "Use another helper folder…".
    [RelayCommand]
    private async Task UseBuiltInHelperAsync()
    {
        if (ManagedFolder is not { } managed || ActiveRun is not null || !CanSetUp) return;
        helperFolder = null;
        await SwitchWorkspaceAsync(managed);
    }

    private static bool SamePath(string a, string b) => string.Equals(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    private async Task<bool> SwitchWorkspaceAsync(string full)
    {
        workspaceGeneration++;
        Workspace = full;
        SaveSettings();
        Loading = false;
        Snapshot = new Snapshot();
        LastRefreshed = null;
        setupDeferred = false;
        checkingSetup = false;
        SetupChecks = [];
        RestoreSetupDraft();
        ShowSetupWizard = !Ready;
        if (!Ready) SetupDraft.Step = SetupStep.Install;
        Selected = null;
        Overview = null;
        TrustName = "";
        await Task.WhenAll(RefreshAsync(), LoadOverviewAsync());
        return true;
    }

    [RelayCommand]
    public Task RefreshAsync()
    {
        if (Workspace is not { } folder || !Ready || Loading || ActiveRun is not null) return Task.CompletedTask;
        Loading = true;
        return refreshTask = LoadSnapshotAsync(folder, workspaceGeneration);
    }

    private async Task LoadSnapshotAsync(string folder, int generation)
    {
        try
        {
            var result = await Engine.SnapshotAsync(folder, platform);
            if (generation != workspaceGeneration) return;
            Snapshot = result;
            if (!Snapshot.Configured && !setupDeferred) ShowSetupWizard = true;
            LastRefreshed = DateTimeOffset.Now;
            Error = null;
        }
        catch (Exception ex)
        {
            if (generation == workspaceGeneration) Error = ex.Message;
        }
        finally
        {
            if (generation == workspaceGeneration) Loading = false;
        }
    }

    public async Task RefreshInventoryAsync()
    {
        if (Loading && refreshTask is not null) await refreshTask;
        await RefreshAsync();
    }

    public Task<T> EngineAsync<T>(string method, object? parameters = null)
    {
        if (Workspace is not { } folder || !Ready) throw new EngineError("Install this project's dependencies first.");
        if (!CanSetUp) throw new EngineError("Finish the session in Workspace first.");
        return Engine.CallAsync<T>(method, folder, parameters, platform);
    }

    public async Task LoadOverviewAsync()
    {
        if (!CanUseWorkspace) return;
        var generation = workspaceGeneration;
        EngineOverview? result = null;
        try { result = await EngineAsync<EngineOverview>("overview"); }
        catch (Exception) { }
        if (generation != workspaceGeneration) return;
        Overview = result;

        try
        {
            var value = await EngineAsync<SettingsPayload>("settings_get");
            if (generation == workspaceGeneration) TrustName = value.Settings.At("trust.name")?.Text ?? "";
        }
        catch (Exception) { }
        if (generation == workspaceGeneration) await RefreshSetupChecksAsync();
    }

    public void DidWrite(string message)
    {
        Notice = message;
        _ = RefreshInventoryAsync();
        _ = LoadOverviewAsync();
        noticeDelay?.Cancel();
        noticeDelay?.Dispose();
        noticeDelay = new CancellationTokenSource();
        _ = ClearNoticeAsync(noticeDelay.Token);
    }

    private async Task ClearNoticeAsync(CancellationToken token)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(4), token); }
        catch (OperationCanceledException) { return; }
        Notice = null;
    }

    private sealed record Exported(string Path);
    private sealed record BackupResult(string Records, string Error);

    [RelayCommand]
    public async Task ExportInventoryAsync()
    {
        try
        {
            var result = await EngineAsync<Exported>("export");
            DidWrite("Exported the inventory to Excel");
            Platform.Open(platform.OpenPath(result.Path));
        }
        catch (Exception ex) { Error = ex.Message; }
    }

    [RelayCommand]
    public async Task BackUpAsync()
    {
        try
        {
            var result = await EngineAsync<BackupResult>("backup_now");
            if (result.Error.Length > 0) Error = result.Error;
            else DidWrite(result.Records.Length == 0 ? "Backup checked; no records to copy" : $"Backed up records: {result.Records}");
        }
        catch (Exception ex) { Error = ex.Message; }
    }

    [RelayCommand]
    private void OpenSetupWizard() => OpenSetup();

    public void OpenSetup(SetupStep? step = null)
    {
        if (!CanSetUp) return;
        if (SetupDraft.Finished) SetupDraft = new SetupDraft { Step = SetupStep.WhoFiles };
        if (step is { } target) SetupDraft.Step = target;
        if (Workspace is null) SetupDraft.Step = SetupStep.Helper;
        else if (!Ready) SetupDraft.Step = SetupStep.Install;
        SetupDraft.Finished = false;
        ShowSetupWizard = true;
        PersistSetupDraft();
    }

    [RelayCommand]
    public void DeferSetup()
    {
        if (!PersistSetupDraft()) return;
        setupDeferred = true;
        ShowSetupWizard = false;
    }

    public void RestoreSetupDraft()
    {
        try
        {
            SetupDraft = setupStore.Read(Workspace) ?? new SetupDraft();
            SetupDraftError = null;
        }
        catch (Exception ex)
        {
            SetupDraft = new SetupDraft();
            SetupDraftError = $"Could not read saved setup: {ex.Message}";
        }
    }

    public bool PersistSetupDraft()
    {
        try
        {
            setupStore.Write(SetupDraft, Workspace);
            SetupDraftError = null;
            OnPropertyChanged(nameof(SetupBanner));
            return true;
        }
        catch (Exception ex)
        {
            SetupDraftError = $"Could not save setup progress: {ex.Message}";
            return false;
        }
    }

    public async Task<bool> RefreshSetupChecksAsync(bool force = false)
    {
        if (!CanUseWorkspace || (checkingSetup && !force)) return false;
        checkingSetup = true;
        var check = ++setupCheckGeneration;
        var generation = workspaceGeneration;
        try
        {
            var checks = await EngineAsync<SetupCheck[]>("check_setup");
            if (generation != workspaceGeneration || check != setupCheckGeneration) return false;
            SetupChecks = checks;
            return true;
        }
        catch (Exception ex)
        {
            if (generation == workspaceGeneration && check == setupCheckGeneration) Error = ex.Message;
            return false;
        }
        finally
        {
            if (check == setupCheckGeneration) checkingSetup = false;
        }
    }

    [RelayCommand]
    public async Task InstallForSetupAsync()
    {
        if (!CanSetUp || Workspace is not { } folder) return;
        Error = null;
        InstallingInMain = true;
        Workflow = Core.Workflow.Install;
        UsingTerminal = false;
        ExitCode = null;
        Running = true;
        SessionEnded(await SetupInstaller.RunAsync(folder));
    }

    public Task StartAsync(Workflow action)
    {
        if (!CanSetUp || Workspace is not { } folder) return Task.CompletedTask;
        if (action == Core.Workflow.Install) return InstallForSetupAsync();
        if (!Ready)
        {
            Error = "Install this project's dependencies first.";
            return Task.CompletedTask;
        }
        Error = null;
        Workflow = action;
        ExitCode = null;
        UsingTerminal = ClassicTerminal && action == Core.Workflow.Menu;
        if (UsingTerminal)
        {
            OpenClassicHelper();
            return Task.CompletedTask;
        }

        var bridge = Platform.Resource("gui_bridge");
        if (!File.Exists(bridge))
        {
            Error = "The app's session runner is missing. Rebuild the app.";
            return Task.CompletedTask;
        }
        try
        {
            Running = true;
            Gui.Start(platform.Python(folder), bridge, folder, action.ToString().ToLowerInvariant());
            ShowClassicHelper = true;
        }
        catch (Exception ex)
        {
            Running = false;
            Error = $"Couldn't start the helper: {ex.Message}";
        }
        return Task.CompletedTask;
    }

    [RelayCommand]
    public void OpenClassicHelper()
    {
        if (!CanUseWorkspace || Workspace is not { } folder) return;
        ClassicTerminal = true;
        Open(() => platform.ClassicHelper(folder));
    }

    public void OpenFiling(IReadOnlyList<string>? serials = null, bool force = false)
    {
        if (!CanUseWorkspace) return;
        FilingPreselect = serials ?? [];
        FilingForce = force;
        ShowFiling = true;
    }

    public void OpenBrowserJob(BrowserJobMode mode, IReadOnlyList<string>? serials = null)
    {
        if (!CanUseWorkspace) return;
        JobPreselect = serials ?? [];
        BrowserJob = mode;
    }

    public bool ConfirmFiling(FilePlan? plan, bool armed, bool loading, bool ssn, bool force, bool acknowledged)
    {
        if (!FilingConfirmation.CanConfirm(plan, armed, loading, Running, Ready, ActiveRun is not null, force, acknowledged))
            return false;
        var serials = plan!.Items.Select(item => item.Serial).ToArray();
        return StartRun(RunKind.File, serials, new Dictionary<string, object?>
        {
            ["serials"] = serials, ["ssn"] = ssn, ["force"] = force, ["confirmed"] = true
        });
    }

    public bool BeginRun(RunKind kind, IReadOnlyList<string> serials, IReadOnlyDictionary<string, object?> payload)
    {
        var job = kind switch
        {
            RunKind.Practice => "practice",
            RunKind.Approvals => "approvals",
            RunKind.CleoPackets => "cleo_packets",
            _ => null
        };
        if (job is null) return false;
        var parameters = new Dictionary<string, object?>(payload) { ["job"] = job };
        return StartRun(kind, serials, parameters);
    }

    private bool StartRun(RunKind kind, IReadOnlyList<string> serials, IReadOnlyDictionary<string, object?> payload)
    {
        if (!CanUseWorkspace || Workspace is not { } folder) return false;
        var baseline = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in Snapshot.Items)
            baseline[item.Serial] = item.Status == "approved" && item.Built ? "approved+built" : item.Status;
        var run = new ActiveRun(kind, serials, baseline, new FilingJob(platform: platform));
        ActiveRun = run;
        run.Job.Start(folder, payload);
        return true;
    }

    [RelayCommand]
    public void EndRun()
    {
        if (ActiveRun is not { } run || run.Job.Running) return;
        if (run.Kind == RunKind.Approvals && run.Job.Approvals is { } report)
        {
            LastApprovals = report;
            LastApprovalsAt = DateTimeOffset.Now;
            LastApprovalsBaseline = run.Baseline.Where(pair => pair.Value is "approved" or "approved+built")
                .Select(pair => pair.Key).ToHashSet();
        }
        ActiveRun = null;
        DidWrite($"{run.Kind.Title()} finished; inventory refreshed");
    }

    [RelayCommand]
    public void Interrupt() => StoppingSession?.Interrupt();

    private void SessionEnded(int code)
    {
        ExitCode = code;
        Running = false;
        InstallingInMain = false;
        OnPropertyChanged(nameof(Ready));
        OnPropertyChanged(nameof(CanUseWorkspace));
        _ = RefreshInventoryAsync();
        _ = LoadOverviewAsync();
    }

    [RelayCommand]
    public void Reveal(string? relative = null)
    {
        if (Workspace is not { } folder) return;
        var path = Path.Combine(folder, relative ?? "");
        OpenPath(File.Exists(path) || Directory.Exists(path) ? path : folder);
    }

    public void OpenPath(string path) => Open(() => platform.OpenPath(path));
    public void OpenDataFolder()
    {
        if ((Workspace ?? ManagedFolder) is { } folder) OpenPath(folder);
    }
    public void RevealPath(string path) => Open(() => platform.RevealPath(path));

    [RelayCommand]
    public void ShowRunLogs() => Open(() => platform.OpenPath(Directory.CreateDirectory(platform.RunLogs).FullName));

    [RelayCommand]
    public void OpenLastRunLog()
    {
        if (!Directory.Exists(platform.RunLogs)) { ShowRunLogs(); return; }
        try { OpenPath(RunLog.Files(platform.RunLogs).FirstOrDefault() ?? platform.RunLogs); }
        catch (Exception ex) { Error = ex.Message; }
    }

    [RelayCommand]
    public void OpenCrashLog()
    {
        if (File.Exists(platform.CrashLogPath)) OpenPath(platform.CrashLogPath);
        else Error = "No crash log yet.";
    }

    private void Open(Func<System.Diagnostics.ProcessStartInfo> info)
    {
        try { Platform.Open(info()); }
        catch (Exception ex) { Error = ex.Message; }
    }
}
