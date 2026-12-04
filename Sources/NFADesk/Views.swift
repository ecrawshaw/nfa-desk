import AppKit
import Combine
import SwiftUI
import class SwiftTerm.LocalProcessTerminalView

private let accent = Color.accentColor

struct RootView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.scenePhase) private var scenePhase
    @Environment(\.openWindow) private var openWindow
    private let timer = Timer.publish(every: 15, on: .main, in: .common).autoconnect()

    var body: some View {
        Group {
            if let run = model.activeRun {
                RunModeView(run: run)
            } else if model.showSetupWizard {
                SetupWizardView(workspace: model.workspace).id(model.workspace?.path ?? "no-workspace")
            } else {
                NavigationSplitView {
                    sidebar
                        .navigationSplitViewColumnWidth(min: 190, ideal: 210, max: 250)
                } detail: {
                    VStack(spacing: 0) {
                        if let notice = model.notice {
                            Label(notice, systemImage: "checkmark.circle.fill")
                                .font(.callout).foregroundStyle(.green)
                                .frame(maxWidth: .infinity, alignment: .leading).padding(12).background(.green.opacity(0.08))
                        }
                        if let error = model.error {
                            HStack {
                                Label(error, systemImage: "exclamationmark.triangle.fill").textSelection(.enabled)
                                Spacer()
                                Button { model.error = nil } label: { Image(systemName: "xmark") }.buttonStyle(.plain)
                            }.font(.callout).padding(12).background(.orange.opacity(0.08))
                        }
                        SetupBanner()
                        if model.installingInMain { WelcomeView() }
                        else {
                            switch model.section {
                            case .inventory: BoardView()
                            case .approvals: ApprovalsPage()
                            case .cleoPackets: CleoPacketsPage()
                            case .presets: PresetsPage()
                            case .documents: DocumentsPage()
                            }
                        }
                    }
                    .navigationTitle(model.section.rawValue)
                    .navigationSubtitle(model.trustName.isEmpty ? "Your workspace" : model.trustName)
                    .toolbar {
                        ToolbarItemGroup(placement: .primaryAction) {
                            if model.loading { ProgressView().controlSize(.small) }
                            Button { model.refresh() } label: { Label("Refresh", systemImage: "arrow.clockwise") }
                                .help("Refresh inventory")
                                .disabled(model.activeRun != nil || model.running)
                        }
                        ToolbarItem(placement: .primaryAction) {
                            Button { model.browserJob = .approvals } label: {
                                Label("Check approvals", systemImage: "checkmark.seal")
                            }
                            .labelStyle(.titleAndIcon)
                            .disabled(model.activeRun != nil || model.running || !model.ready)
                        }
                        ToolbarItem(placement: .primaryAction) {
                            AddItemsMenu().environmentObject(model)
                        }
                    }
                }
            }
        }
        .sheet(isPresented: $model.showAdd) { AddItemSheet().environmentObject(model) }
        .sheet(isPresented: $model.showSetup) { SetupCheckSheet().environmentObject(model) }
        .sheet(isPresented: $model.showPresets) { PresetSheet().environmentObject(model) }
        .sheet(isPresented: $model.showFiling) { FilingWizard(preselected: model.filingPreselect, force: model.filingForce).environmentObject(model) }
        .sheet(isPresented: $model.showResolve) { ResolveSheet().environmentObject(model) }
        .sheet(item: $model.browserJob) { BrowserJobSheet(mode: $0).environmentObject(model) }
        .sheet(isPresented: $model.showSettings) { SettingsView().environmentObject(model) }
        .sheet(isPresented: $model.showAdvanced) { AdvancedSheet().environmentObject(model) }
        .sheet(isPresented: $model.showNfaAdd) { NfaAddSheet().environmentObject(model) }
        .sheet(isPresented: $model.showPhone) { PhoneSheet().environmentObject(model) }
        .alert("Records copied", isPresented: Binding(get: { model.migrationNotice != nil },
                                                      set: { if !$0 { model.migrationNotice = nil } })) {
            Button("OK", role: .cancel) { model.migrationNotice = nil }
        } message: { Text(model.migrationNotice ?? "") }
        .onAppear { model.loadOverview() }
        .onChange(of: model.showSettings) { _, shown in
            if !shown { Task { await model.refreshSetupChecks() } }
        }
        .onChange(of: model.showClassicHelper) { _, show in
            if show { openWindow(id: "classic-helper"); model.showClassicHelper = false }
        }
        .onReceive(timer) { _ in if scenePhase == .active && !model.running { model.refresh() } }
        .onChange(of: scenePhase) { _, value in if value == .active { model.refresh(); model.loadOverview() } }
    }
    private var sidebar: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 10) {
                Image(systemName: "rectangle.split.3x1")
                    .font(.system(size: 19, weight: .medium))
                    .foregroundStyle(.white)
                    .frame(width: 36, height: 36)
                    .background(LinearGradient(colors: [Color.accentColor, Color(nsColor: .systemIndigo)],
                                               startPoint: .topLeading, endPoint: .bottomTrailing),
                                in: RoundedRectangle(cornerRadius: 9))
                    .accessibilityHidden(true)
                Text("NFA Desk").font(.system(size: 18, weight: .semibold))
            }
            .padding(.horizontal, 8).padding(.top, 24).padding(.bottom, 28)
            sidebarGroup("WORKSPACE", sections: [.inventory, .approvals, .cleoPackets])
            sidebarGroup("LIBRARY", sections: [.presets, .documents]).padding(.top, 24)
            Spacer()
            Button { model.showSettings = true } label: { Label("Settings", systemImage: "gearshape") }
                .buttonStyle(.plain).padding(12).disabled(model.running)
            Button { model.showPhone = true } label: { Label("Open on my phone", systemImage: "iphone") }
                .buttonStyle(.plain).padding(12).disabled(model.running)
            Divider().padding(.vertical, 8)
            Label {
                VStack(alignment: .leading, spacing: 4) {
                    Text(model.trustName.isEmpty ? "Your workspace" : model.trustName).fontWeight(.medium)
                    Text(model.snapshot.remote ? "Server snapshot" : "Stored on this Mac").foregroundStyle(.secondary)
                }.font(.caption)
            } icon: { Image(systemName: "building.2.crop.circle").font(.title2).foregroundStyle(.secondary) }
            .padding(12)
        }.padding(.horizontal, 8)
    }

    private func sidebarGroup(_ title: String, sections: [Section]) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title).font(.system(size: 10, weight: .semibold)).foregroundStyle(.secondary).padding(.horizontal, 12).padding(.bottom, 5)
            ForEach(sections) { section in
                Button { model.section = section } label: {
                    HStack {
                        Label(section.rawValue, systemImage: section.icon)
                        Spacer()
                        if let count = count(section) { Text(count.formatted()).font(.caption).foregroundStyle(.secondary) }
                    }.padding(10).contentShape(Rectangle())
                        .foregroundStyle(model.section == section ? Color.accentColor : Color.primary)
                        .background(model.section == section ? Color.accentColor.opacity(0.14) : .clear, in: RoundedRectangle(cornerRadius: 7))
                }.buttonStyle(.plain)
            }
        }
    }

    private func count(_ section: Section) -> Int? {
        switch section {
        case .inventory: model.snapshot.items.count
        case .approvals: model.snapshot.items.filter { $0.status == "approved" && !$0.built }.count
        case .cleoPackets: model.snapshot.items.filter { $0.status == "filed" }.count
        default: nil
        }
    }
}

struct WelcomeView: View {
    @EnvironmentObject var model: AppModel
    var body: some View {
        if model.running {
            WorkspaceView()
        } else {
            VStack(spacing: 20) {
                Image(systemName: "doc.text.magnifyingglass").font(.system(size: 62)).foregroundStyle(accent)
                Text(model.workspace == nil ? "Your forms. One workspace." : "Set up your workspace").font(.largeTitle.bold())
                Text(model.workspace == nil ? "Connect your existing eforms-form1 folder to see your inventory and run the helper." :
                        "Install the helper's private Python environment and browser. The installer runs here and shows its progress.")
                    .foregroundStyle(.secondary).multilineTextAlignment(.center).frame(maxWidth: 440)
                if model.workspace != nil {
                    Button("Install Dependencies") { model.start(.install) }.buttonStyle(.borderedProminent).controlSize(.large)
                }
                if model.managedFolder == nil {
                    Button("Choose eforms-form1 Folder…") { model.chooseWorkspace() }.controlSize(.large)
                }
            }.frame(maxWidth: .infinity, maxHeight: .infinity)
        }
    }
}

struct WorkspaceView: View {
    @EnvironmentObject var model: AppModel
    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            HStack {
                VStack(alignment: .leading, spacing: 5) {
                    Text("Workspace").font(.system(size: 30, weight: .bold))
                    Text(model.usingTerminal ? "The original helper, in its terminal." : "The helper's questions, as native controls.").foregroundStyle(.secondary)
                }
                Spacer()
                if model.running {
                    Label("Session active", systemImage: "circle.fill").font(.caption).foregroundStyle(.green)
                    Button("Interrupt", role: .destructive) { model.interrupt() }.help("Send Ctrl-C so the helper can clean up its session")
                } else if model.workflow != nil {
                    Label(model.exitCode == 0 ? "Completed" : "Session ended", systemImage: model.exitCode == 0 ? "checkmark.circle" : "stop.circle").foregroundStyle(.secondary)
                }
            }
            HStack {
                Button { model.start(.menu) } label: { Label("eForms menu", systemImage: "list.bullet.rectangle") }.buttonStyle(.borderedProminent)
                Button("Settings") { model.showSettings = true }
                Button("Check setup") { model.showSetup = true }
                Menu("More") {
                    Button("File queued items") { model.openFiling() }
                    Button("Practice run") { model.browserJob = .practice }
                    Button("Check approvals") { model.browserJob = .approvals }
                    Button("Make CLEO packets") { model.browserJob = .cleoPackets }
                    Button("Advanced…") { model.showAdvanced = true }
                    Button("Export inventory") { model.start(.export) }
                    Button("Back up records") { model.start(.backup) }
                    Divider()
                    Button("Install / repair dependencies") { model.start(.install) }
                    Divider()
                    Toggle("Use the classic terminal", isOn: $model.classicTerminal)
                }
                Spacer()
                Text(model.workflow?.title ?? "Ready").font(.caption).foregroundStyle(.secondary)
            }.disabled(model.running || model.workspace == nil)
            // A GeometryReader takes exactly the space it's offered, so nothing inside (a tall filing panel,
            // a long question) can make the window's content taller than the window.
            GeometryReader { geo in
                ZStack {
                    // Both stay mounted: switching views never ends a session.
                    TerminalHost(view: model.terminal).frame(minWidth: 0, minHeight: 0).opacity(model.usingTerminal ? 1 : 0)
                        .allowsHitTesting(model.usingTerminal)
                    GuiSessionView(session: model.gui).opacity(model.usingTerminal ? 0 : 1)
                        .allowsHitTesting(!model.usingTerminal)
                    if model.workflow == nil {
                        VStack(spacing: 14) {
                            Image(systemName: "list.bullet.rectangle").font(.system(size: 36)).foregroundStyle(accent.opacity(0.7))
                            Text("Choose a workflow to get started").font(.headline)
                            Text("Start with the eForms menu. Each question appears here as buttons and fields.").foregroundStyle(.secondary)
                        }.frame(maxWidth: .infinity, maxHeight: .infinity)
                            .background(Color(nsColor: .textBackgroundColor))
                    }
                }.frame(width: geo.size.width, height: geo.size.height)
            }.frame(maxWidth: .infinity, maxHeight: .infinity)
                .clipShape(RoundedRectangle(cornerRadius: 12))
                .overlay(RoundedRectangle(cornerRadius: 12).stroke(.quaternary))
            HStack(spacing: 7) {
                Image(systemName: "keyboard")
                Text(model.usingTerminal ? "↑ ↓ navigate · Return select · Ctrl-C interrupt · Your login, email code, and PIN stay in the browser."
                     : "↑ ↓ or 1–9 pick · Return confirms · Esc cancels the question · Your login, email code, and PIN stay in the browser.")
                Spacer()
                if !model.usingTerminal && model.workflow != nil {
                    Button("Copy transcript") {
                        NSPasteboard.general.clearContents()
                        NSPasteboard.general.setString(model.gui.transcript, forType: .string)
                    }.buttonStyle(.plain).foregroundStyle(accent)
                }
            }.font(.system(size: 11)).foregroundStyle(.secondary)
        }.padding(28)

    }
}

struct TerminalHost: NSViewRepresentable {
    let view: LocalProcessTerminalView
    func makeNSView(context: Context) -> LocalProcessTerminalView { view }
    func updateNSView(_ nsView: LocalProcessTerminalView, context: Context) {}
}

/// Used by the filing and advanced sheets as well as the inventory.
struct StatusBadge: View {
    let status: String
    private var color: Color {
        switch status {
        case "approved": .green
        case "filed": .orange
        case "pending", "disapproved": .red
        default: .blue
        }
    }
    private var title: String {
        switch status {
        case "", "queued": "Queued"
        case "filed": "Pending"
        case "pending": "Needs attention"
        default: status.capitalized
        }
    }
    var body: some View {
        HStack(spacing: 5) { Circle().frame(width: 5, height: 5); Text(title) }
            .font(.system(size: 11, weight: .medium)).foregroundStyle(color)
            .padding(.horizontal, 9).padding(.vertical, 5).background(color.opacity(0.1), in: Capsule())
    }
}

/// The toolbar's prominent (blue) "Add items" button, as in the Pipeline mockup. A toolbar Menu ignores prominent
/// styles on recent macOS, so it's a Button that opens a small popover of the three choices.
struct AddItemsMenu: View {
    @EnvironmentObject var model: AppModel
    @State private var open = false
    var body: some View {
        let button = Button { open = true } label: { Label("Add items", systemImage: "plus") }
            .labelStyle(.titleAndIcon)
            .tint(.accentColor)
            .disabled(model.activeRun != nil || model.running || !model.ready)
            .popover(isPresented: $open, arrowEdge: .bottom) {
                VStack(alignment: .leading, spacing: 2) {
                    choice("Suppressor…", "plus.circle") { model.showAdd = true }
                    choice("From a preset…", "square.grid.2x2") { model.showPresets = true }
                    choice("SBR / SBS / AOW…", "scope") { model.showNfaAdd = true }
                }.padding(6).frame(width: 220)
            }
        if #available(macOS 26.0, *) {
            button.buttonStyle(.glassProminent)
        } else {
            button.buttonStyle(.borderedProminent)
        }
    }

    private func choice(_ title: String, _ icon: String, _ action: @escaping () -> Void) -> some View {
        Button { open = false; action() } label: {
            Label(title, systemImage: icon).frame(maxWidth: .infinity, alignment: .leading)
                .padding(.horizontal, 8).padding(.vertical, 6).contentShape(Rectangle())
        }.buttonStyle(.plain)
    }
}
