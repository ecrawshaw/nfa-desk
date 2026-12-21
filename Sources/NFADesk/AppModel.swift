import AppKit
import SwiftUI
import SwiftTerm

@MainActor
final class AppModel: NSObject, ObservableObject, LocalProcessTerminalViewDelegate {
    static let helperDownloadURL = URL(string: "https://github.com/SK360/eforms-form1")!
    @Published var showSetupWizard = false
    @Published var setupDraft = SetupDraft()
    @Published var setupChecks: [SetupCheck] = []
    @Published var setupDraftError: String?
    let setupInstaller = SetupInstaller()
    private let setupStore = SetupDraftStore()
    private var setupDeferred = false
    private var checkingSetup = false
    private var setupCheckGeneration = UUID()

    var setupBanner: String? {
        SetupDraft.banner(draft: setupDraft.settings != nil || !setupDraft.done.isEmpty ? setupDraft : nil, configured: snapshot.configured, problems: setupChecks)
    }
    func restoreSetupDraft() {
        do { setupDraft = try setupStore.read(workspace: workspace) ?? SetupDraft(); setupDraftError = nil }
        catch { setupDraft = SetupDraft(); setupDraftError = "Could not read saved setup: \(error.localizedDescription)" }
    }
    @discardableResult func persistSetupDraft() -> Bool {
        do { try setupStore.write(setupDraft, workspace: workspace); setupDraftError = nil; return true }
        catch { setupDraftError = "Could not save setup progress: \(error.localizedDescription)"; return false }
    }
    func openSetup(at step: SetupStep? = nil) {
        guard !running, activeRun == nil else { return }
        if setupDraft.finished {
            setupDraft = SetupDraft()
            setupDraft.step = .whoFiles
        }
        if let step { setupDraft.step = step }
        if workspace == nil { setupDraft.step = .helper }
        else if !ready { setupDraft.step = .install }
        setupDraft.finished = false
        showSetupWizard = true
        persistSetupDraft()
    }
    func deferSetup() {
        guard persistSetupDraft() else { return }
        setupDeferred = true; showSetupWizard = false
    }
    private func evaluateSetup() {
        if !snapshot.configured && !setupDeferred { showSetupWizard = true }
    }
    @discardableResult func refreshSetupChecks(force: Bool = false) async -> Bool {
        guard ready, !running, activeRun == nil, !checkingSetup || force else { return false }
        checkingSetup = true
        let previous = workspace, generation = UUID()
        setupCheckGeneration = generation
        defer { if setupCheckGeneration == generation { checkingSetup = false } }
        do {
            let checks = try await engine("check_setup", as: [SetupCheck].self)
            guard workspace == previous, setupCheckGeneration == generation else { return false }
            setupChecks = checks
            return true
        } catch {
            if workspace == previous, setupCheckGeneration == generation { self.error = error.localizedDescription }
            return false
        }
    }
    func installForSetup() {
        guard !running, activeRun == nil, let workspace else { return }
        error = nil
        running = true; installingInMain = true; workflow = .install; usingTerminal = false
        Task {
            let code = await setupInstaller.run(workspace: workspace)
            sessionEnded(code)
        }
    }

    @Published var section: Section = .inventory
    @Published var workspace: URL? {
        didSet {
            if workspace != oldValue {
                lastApprovals = nil
                lastApprovalsAt = nil
                lastApprovalsBaseline = []
            }
        }
    }
    @Published var snapshot = Snapshot()
    @Published var loading = false
    @Published var error: String?
    @Published var running = false
    @Published var workflow: Workflow?
    @Published var exitCode: Int32?
    @Published var search = ""
    @Published var filter = "All"
    @Published var selected: String?
    @Published var installingInMain = false
    @Published var showClassicHelper = false
    @Published var trustName = ""
    @Published var lastRefreshed: Date?
    @Published var overview: EngineOverview?
    @Published var showPresets = false
    @Published var showFiling = false
    @Published var showResolve = false
    var filingPreselect: [String] = []
    @Published var browserJob: BrowserJobSheet.Mode?
    @Published var showSettings = false

    var filingForce = false
    @Published var showAdvanced = false
    @Published var showNfaAdd = false
    @Published var showPhone = false
    /// Non-nil while a browser job runs: the window shows RunModeView instead of the library (RunContract.swift).
    @Published var activeRun: ActiveRun?
    /// Serials a BrowserJobSheet starts with (practice: the first one; CLEO packets: the picked ones).
    @Published var jobPreselect: [String] = []
    /// Preset id PresetSheet opens with (Presets page), nil = let the user choose.
    @Published var presetPreselect: String?
    /// The last Check approvals result this session (set by endRun), shown on the Approvals page.
    @Published var lastApprovals: ApprovalsReport?
    @Published var lastApprovalsAt: Date?
    @Published var lastApprovalsBaseline: Set<String> = []

    func openFiling(_ serials: [String] = [], force: Bool = false) {
        filingPreselect = serials
        filingForce = force
        showFiling = true
    }
    @Published var showAdd = false
    @Published var showSetup = false
    @Published var notice: String?
    private var noticeTask: Task<Void, Never>?
    private var terminalActivity: NSObjectProtocol?
    /// Classic mode: workflows run in the embedded terminal, as before the native Workspace.
    @Published var classicTerminal = UserDefaults.standard.bool(forKey: "classicTerminal") {
        didSet { UserDefaults.standard.set(classicTerminal, forKey: "classicTerminal") }
    }
    /// The running (or last) workflow used the terminal: the installer always does.
    @Published var usingTerminal = false
    let terminal = LocalProcessTerminalView(frame: NSRect(x: 0, y: 0, width: 900, height: 550))
    let gui = GuiSession()
    private var refreshTask: Task<Void, Never>?
    private var refreshGeneration = UUID()
    private(set) var managedFolder: URL?
    @Published var migrationNotice: String?

    override init() {
        super.init()
        terminal.processDelegate = self
        gui.onExit = { [weak self] code in self?.sessionEnded(code) }
        terminal.font = NSFont.monospacedSystemFont(ofSize: 13, weight: .regular)
        terminal.nativeBackgroundColor = NSColor(red: 0.055, green: 0.065, blue: 0.09, alpha: 1)
        terminal.nativeForegroundColor = NSColor(red: 0.87, green: 0.89, blue: 0.94, alpha: 1)
        // Before the rename the app was "eForms Form 1" (com.ecrawshaw.eforms-form1): carry its settings over once.
        if UserDefaults.standard.string(forKey: "workspace") == nil,
           let old = UserDefaults(suiteName: "com.ecrawshaw.eforms-form1") {
            if let path = old.string(forKey: "workspace") { UserDefaults.standard.set(path, forKey: "workspace") }
            classicTerminal = old.bool(forKey: "classicTerminal")
        }
        let saved = UserDefaults.standard.string(forKey: "workspace")
        let directory = Bundle.main.bundleURL.deletingLastPathComponent()
        let bundled = Bundle.main.resourceURL.map {
            ManagedHelper(bundle: $0.appendingPathComponent("helper", isDirectory: true), folder: ManagedHelper.userFolder)
        }
        if let bundled, bundled.isBundled {
            managedFolder = bundled.folder
            do {
                let old = try bundled.prepare {
                    let previous = saved.map { [URL(fileURLWithPath: $0)] } ?? []
                    return previous + WorkspaceDiscovery.nearby(directory).filter(WorkspaceDiscovery.isWorkspace)
                }
                // A folder chosen with "Use another helper folder…" stays chosen (issue #1); otherwise the built-in copy.
                let chosen = UserDefaults.standard.string(forKey: AppModel.helperFolderKey).map { URL(fileURLWithPath: $0) }
                workspace = chosen.flatMap { WorkspaceDiscovery.isWorkspace($0) ? $0 : nil } ?? bundled.folder
                if let old {
                    migrationNotice = "Your records were copied from \(old.path). From now on NFA Desk uses its own copy (Settings → Open data folder), so don't file from that folder's menu any more. Keep it as a backup: your photo, fingerprint or trust PDF may still be there."
                }
            } catch {
                self.error = "Could not prepare the bundled helper: \(error.localizedDescription)"
            }
        } else {
            workspace = WorkspaceDiscovery.find(override: ProcessInfo.processInfo.environment["EFORMS_WORKSPACE"],
                                                saved: saved, directory: directory)
        }
        restoreSetupDraft()
        showSetupWizard = workspace == nil || !ready
        if workspace == nil { setupDraft.step = .helper }
        else if !ready { setupDraft.step = .install }
    }

    var ready: Bool {
        guard let workspace else { return false }
        return FileManager.default.isExecutableFile(atPath: workspace.appendingPathComponent(".venv/bin/python").path)
    }

    var visibleItems: [InventoryItem] {
        snapshot.items.filter { item in
            item.matches(search) && (filter == "All" ||
                (filter == "In progress" && item.isWaiting) ||
                item.status.localizedCaseInsensitiveCompare(filter) == .orderedSame)
        }
    }

    func chooseWorkspace() {
        guard activeRun == nil else { return }
        guard !running else { showClassicHelper = true; return }
        let panel = NSOpenPanel()
        panel.title = "Choose your eforms-form1 folder"
        panel.message = "Choose the project folder containing atf, src, and your data folder."
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.allowsMultipleSelection = false
        guard panel.runModal() == .OK, let url = panel.url else { return }
        guard WorkspaceDiscovery.isWorkspace(url) else {
            error = "That folder doesn't contain eforms-form1. Choose the project folder containing src/ui.py."
            return
        }
        if let managedFolder {
            // The built-in copy is used unless another folder is saved here; "workspace" stays the pre-bundle folder.
            if url.standardizedFileURL.path == managedFolder.standardizedFileURL.path {
                UserDefaults.standard.removeObject(forKey: AppModel.helperFolderKey)
            } else {
                UserDefaults.standard.set(url.path, forKey: AppModel.helperFolderKey)
            }
        } else {
            UserDefaults.standard.set(url.path, forKey: "workspace")
        }
        switchWorkspace(to: url)
    }

    /// Go back to NFA Desk's own copy of the helper after "Use another helper folder…".
    func useBuiltInHelper() {
        guard let managedFolder, activeRun == nil, !running else { return }
        UserDefaults.standard.removeObject(forKey: AppModel.helperFolderKey)
        switchWorkspace(to: managedFolder)
    }

    /// True when a bundled app is using a folder chosen with "Use another helper folder…".
    var usingOtherHelper: Bool {
        guard let managedFolder, let workspace else { return false }
        return workspace.standardizedFileURL.path != managedFolder.standardizedFileURL.path
    }

    static let helperFolderKey = "helperFolder"

    private func switchWorkspace(to url: URL) {
        workspace = url
        refreshTask?.cancel(); loading = false
        snapshot = Snapshot()
        setupDeferred = false; setupChecks = []
        restoreSetupDraft()
        showSetupWizard = !ready
        if !ready { setupDraft.step = .install }
        selected = nil
        overview = nil
        refresh()
        loadOverview()
    }

    func openDataFolder() {
        if let folder = workspace ?? managedFolder { NSWorkspace.shared.open(folder) }
    }

    func refresh() {
        guard let workspace, ready, !loading, activeRun == nil else { return }
        loading = true
        let previous = workspace, generation = UUID()
        refreshGeneration = generation
        refreshTask = Task {
            do {
                guard let script = Bundle.main.url(forResource: "snapshot", withExtension: "py") else {
                    throw CocoaError(.fileNoSuchFile)
                }
                let executable = workspace.appendingPathComponent(".venv/bin/python").path
                let result = try await Task.detached {
                    let process = Process()
                    process.executableURL = URL(fileURLWithPath: executable)
                    process.arguments = [script.path, previous.path]
                    process.currentDirectoryURL = previous
                    let output = Pipe()
                    // Merge stderr into stdout and drain before waiting, avoiding pipe deadlocks.
                    process.standardOutput = output
                    process.standardError = output
                    try process.run()
                    let bytes = output.fileHandleForReading.readDataToEndOfFile()
                    process.waitUntilExit()
                    guard process.terminationStatus == 0 else {
                        throw NSError(domain: "Snapshot", code: Int(process.terminationStatus),
                            userInfo: [NSLocalizedDescriptionKey: String(decoding: bytes, as: UTF8.self)])
                    }
                    return try JSONDecoder().decode(Snapshot.self, from: bytes)
                }.value
                if self.workspace == previous, refreshGeneration == generation {
                    snapshot = result
                    evaluateSetup()
                    lastRefreshed = Date()
                    error = nil
                }
            } catch {
                if self.workspace == previous, refreshGeneration == generation { self.error = error.localizedDescription }
            }
            if refreshGeneration == generation { loading = false }
        }
    }

    /// Wait for an older read, then fetch a snapshot that includes the newly added practice item.
    func refreshInventory() async {
        if loading { await refreshTask?.value }
        refresh()
        await refreshTask?.value
    }

    /// A native screen's call into the helper's engine (Resources/engine.py).
    func engine<T: Decodable>(_ method: String, _ params: [String: Any] = [:], as type: T.Type) async throws -> T {
        guard let workspace, ready else { throw EngineError(message: "Install this project's dependencies first.") }
        guard !running, activeRun == nil else { throw EngineError(message: "Finish the session in Workspace first.") }
        return try await Engine.call(method, params, workspace: workspace, as: type)
    }

    func loadOverview() {
        guard ready, !running, activeRun == nil else { return }
        let previous = workspace
        Task {
            let result = try? await engine("overview", as: EngineOverview.self)
            guard workspace == previous else { return }
            overview = result
            struct SettingsName: Decodable { let settings: JSONValue }
            if let value = try? await engine("settings_get", as: SettingsName.self) {
                guard workspace == previous else { return }
                trustName = value.settings.value(at: "trust.name")?.string ?? ""
            }
            await refreshSetupChecks()
        }
    }

    /// After a native write: say so, and read the records again.
    func didWrite(_ message: String) {
        notice = message
        refresh()
        loadOverview()
        noticeTask?.cancel()
        noticeTask = Task { try? await Task.sleep(for: .seconds(4)); if !Task.isCancelled { notice = nil } }
    }

    func exportInventory() {
        Task {
            do {
                struct Exported: Decodable { let path: String }
                let result = try await engine("export", as: Exported.self)
                didWrite("Exported the inventory to Excel")
                NSWorkspace.shared.open(URL(fileURLWithPath: result.path))
            } catch { self.error = error.localizedDescription }
        }
    }

    func start(_ action: Workflow) {
        guard !running, activeRun == nil, let workspace else { return }
        installingInMain = action == .install && !ready
        if !installingInMain { showClassicHelper = true }
        if action != .install && !ready {
            error = "Install this project's dependencies first."
            return
        }
        let terminalMode = action == .install || classicTerminal
        guard let script = Bundle.main.url(forResource: terminalMode ? "session" : "gui_bridge", withExtension: "py") else {
            error = "The app's session runner is missing. Rebuild the Mac app."
            return
        }
        error = nil
        workflow = action
        exitCode = nil
        var env = ProcessInfo.processInfo.environment
        env["LANG"] = "en_US.UTF-8"
        env["PYTHONUNBUFFERED"] = "1"
        env["PATH"] = workspace.appendingPathComponent(".venv/bin").path + ":/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin"
        usingTerminal = terminalMode
        if !terminalMode {
            do {
                try gui.start(python: workspace.appendingPathComponent(".venv/bin/python"), bridge: script,
                              workspace: workspace, action: action.rawValue, environment: env)
                running = true
            } catch {
                self.error = "Couldn't start the helper: \(error.localizedDescription)"
            }
            return
        }
        terminal.feed(text: "\u{1b}[2J\u{1b}[H")
        terminalActivity = ProcessInfo.processInfo.beginActivity(options: [.userInitiated, .idleSystemSleepDisabled],
                                                                 reason: "A Form 1 helper session is running")
        env["TERM"] = "xterm-256color"
        env["COLORTERM"] = "truecolor"
        running = true
        terminal.startProcess(
            executable: action == .install ? "/bin/bash" : workspace.appendingPathComponent(".venv/bin/python").path,
            args: action == .install ? [workspace.appendingPathComponent("install.sh").path] : [script.path, workspace.path, action.rawValue],
            environment: env.map { "\($0.key)=\($0.value)" },
            currentDirectory: workspace.path)
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            self.terminal.window?.makeFirstResponder(self.terminal)
        }
    }

    func interrupt() {
        guard running else { return }
        if setupInstaller.running { setupInstaller.interrupt(); return }
        if usingTerminal { terminal.send(txt: "\u{03}") } else { gui.interrupt() }
    }

    func reveal(_ relative: String = "") {
        guard let workspace else { return }
        let url = workspace.appendingPathComponent(relative)
        if FileManager.default.fileExists(atPath: url.path) { NSWorkspace.shared.open(url) }
        else { NSWorkspace.shared.open(workspace) }
    }

    nonisolated func sizeChanged(source: LocalProcessTerminalView, newCols: Int, newRows: Int) {}
    nonisolated func setTerminalTitle(source: LocalProcessTerminalView, title: String) {}
    nonisolated func hostCurrentDirectoryUpdate(source: TerminalView, directory: String?) {}
    nonisolated func processTerminated(source: TerminalView, exitCode: Int32?) {
        Task { @MainActor [weak self] in
            self?.terminal.feed(text: "\r\n\u{1b}[90mSession ended\(exitCode.map { " (exit \($0))" } ?? ""). Choose an action above to continue.\u{1b}[0m\r\n")
            self?.sessionEnded(exitCode)
        }
    }

    private func sessionEnded(_ exitCode: Int32?) {
        if let terminalActivity { ProcessInfo.processInfo.endActivity(terminalActivity) }
        terminalActivity = nil
        running = false
        installingInMain = false
        self.exitCode = exitCode
        refresh()
        loadOverview()
    }
}
