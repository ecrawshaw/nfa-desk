import AppKit
import SwiftUI

struct DeskTextFieldStyle: TextFieldStyle {
    func _body(configuration: TextField<Self._Label>) -> some View {
        configuration.textFieldStyle(.roundedBorder)
            .overlay {
                RoundedRectangle(cornerRadius: 5)
                    .strokeBorder(Color.primary.opacity(0.22), lineWidth: 1)
                    .allowsHitTesting(false)
            }
    }
}

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate {
    weak var model: AppModel?
    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        NSApp.activate(ignoringOtherApps: true)
        DispatchQueue.main.async { NSApp.windows.first?.delegate = self }
    }
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        canClose() ? .terminateNow : .terminateCancel
    }
    func windowShouldClose(_ sender: NSWindow) -> Bool { canClose() }
    private func canClose() -> Bool {
        guard let model else { return true }
        guard model.persistSetupDraft() else { return false }
        if let run = model.activeRun, run.job.running {
            let alert = NSAlert()
            alert.messageText = "A browser run is still active"
            alert.informativeText = "Use Stop in the run window and wait for the helper to log out before closing."
            alert.addButton(withTitle: "Return to Run")
            alert.runModal()
            return false
        }
        guard model.running else { return true }
        if !model.installingInMain { model.showClassicHelper = true }
        let alert = NSAlert()
        alert.messageText = "A session is still running"
        alert.informativeText = "Finish the session in Workspace, or interrupt it and wait for it to end before closing the app."
        alert.addButton(withTitle: "Return to Session")
        alert.addButton(withTitle: "Interrupt Session")
        if alert.runModal() == .alertSecondButtonReturn { model.interrupt() }
        return false
    }
}

@main
struct NFADeskApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) var delegate
    @Environment(\.openWindow) private var openWindow
    @StateObject private var model = AppModel()
    var body: some Scene {
        Window("NFA Desk", id: "main") {
            RootView()
                .textFieldStyle(DeskTextFieldStyle())
                .environmentObject(model)
                .frame(minWidth: 1060, minHeight: 700)
                .onAppear { delegate.model = model; model.refresh() }
        }
        .defaultSize(width: 1280, height: 820)
        .commands {
            CommandGroup(after: .newItem) {
                if model.managedFolder == nil {
                    Button("Choose Project Folder…") { model.chooseWorkspace() }
                        .keyboardShortcut("o")
                        .disabled(model.running || model.activeRun != nil)
                }
                Button("Show Project in Finder") { model.reveal() }
                    .keyboardShortcut("o", modifiers: [.command, .shift])
                Divider()
                Button("Refresh Inventory") { model.refresh() }.keyboardShortcut("r")
            }
            CommandMenu("Debug") {
                Button("Use another helper folder…") { model.chooseWorkspace() }
                    .disabled(model.running || model.activeRun != nil)
                if model.usingOtherHelper {
                    Button("Use built-in helper") { model.useBuiltInHelper() }
                        .disabled(model.running || model.activeRun != nil)
                }
                Divider()
                Button("Show run logs") { RunLog.showFolder() }
                Button("Open last run log") { RunLog.openLast() }
                Divider()
                Button("Preview run screen (sample data)") { openWindow(id: "run-preview") }
                Button("Classic helper (terminal)…") {
                    model.classicTerminal = true
                    openWindow(id: "classic-helper")
                }.disabled(model.activeRun != nil || model.installingInMain)
            }
            CommandMenu("Workflows") {
                Button("Set Up NFA Desk…") { model.openSetup() }.disabled(model.running || model.activeRun != nil)
                Divider()
                Button("Add Items…") { model.showAdd = true }.keyboardShortcut("n").disabled(model.running || model.activeRun != nil || !model.ready)
                Button("Check Setup…") { model.showSetup = true }.disabled(model.running || model.activeRun != nil || !model.ready)
                Button("File Queued Items…") { model.openFiling() }.disabled(model.running || model.activeRun != nil || !model.ready)
                Button("Settings") { model.showSettings = true }.disabled(model.running || model.activeRun != nil || !model.ready)
                Divider()
                Button("Interrupt Session") { model.interrupt() }.disabled(!model.running)
            }
        }
        Window("Run preview · sample data", id: "run-preview") {
            RunPreview().frame(minWidth: 1060, minHeight: 700)
        }.defaultSize(width: 1280, height: 820)

        Window("Classic helper", id: "classic-helper") {
            WorkspaceView().environmentObject(model).frame(minWidth: 900, minHeight: 650)
                .onAppear {
                    DispatchQueue.main.async {
                        for window in NSApp.windows where window.title == "Classic helper" { window.delegate = delegate }
                    }
                }
        }.defaultSize(width: 1100, height: 750)

    }
}
