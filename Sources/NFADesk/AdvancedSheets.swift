import AppKit
import SwiftUI

private struct RefileItem: Decodable, Identifiable, Hashable {
    let serial: String
    let caliber: String
    let status: String
    let application: String
    var id: String { serial }
}

private struct RefileList: Decodable { let items: [RefileItem] }
private struct Redated: Decodable { let written: [String]; let problems: [String] }
private struct PreviewLine: Decodable, Hashable { let kind: String; let text: String }
private struct PreviewResult: Decodable { let lines: [PreviewLine] }
private struct BackupResult: Decodable {
    let records: String
    let folder: String
    let copied_files: Int
    let copied_bytes: Int
    let error: String
}

/// Advanced: preview the steps, re-date a 5320.23, re-file, back up now. Practice runs and CLEO packets have their
/// own sheets (BrowserJobSheet); capture and updates stay in the Workspace menu.
struct AdvancedSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var tab = 0
    @State private var serial = ""
    @State private var date = Self.today
    @State private var busy = false
    @State private var error: String?
    @State private var message: [String] = []
    @State private var lines: [PreviewLine] = []
    @State private var refile: [RefileItem] = []

    private static var today: String {
        let f = DateFormatter(); f.dateFormat = "MM/dd/yyyy"; return f.string(from: Date())
    }
    private var all: [InventoryItem] { model.snapshot.items.reversed() }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Advanced").font(.title2.bold())
            Picker("", selection: $tab) {
                Text("Preview steps").tag(0)
                Text("Re-date a 5320.23").tag(1)
                Text("Re-file").tag(2)
                Text("Back up now").tag(3)
                Text("Updates").tag(4)
            }.pickerStyle(.segmented).labelsHidden()
            .onChange(of: tab) { _, _ in error = nil; message = []; lines = [] }
            Group {
                switch tab {
                case 0: previewTab
                case 1: redateTab
                case 2: refileTab
                case 3: backupTab
                default: UpdatePane()
                }
            }.frame(maxHeight: .infinity, alignment: .top)
            ForEach(message, id: \.self) { Text($0).foregroundStyle(.green).textSelection(.enabled) }
            if let error { Text(error).foregroundStyle(.red).textSelection(.enabled) }
            HStack { Spacer(); Button("Close") { dismiss() }.keyboardShortcut(.cancelAction) }
        }
        .padding(24).frame(width: 760, height: 600)
        .task {
            serial = all.first?.serial ?? ""
            refile = (try? await model.engine("refile_candidates", as: RefileList.self))?.items ?? []
        }
    }

    private var serialPicker: some View {
        Picker("Item", selection: $serial) {
            ForEach(all) { Text("\($0.serial)  (caliber \($0.caliber), \($0.status.isEmpty ? "queued" : $0.status))").tag($0.serial) }
        }.frame(maxWidth: 460)
    }

    private var previewTab: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Shows every portal step with the values it would type, without opening the browser.").foregroundStyle(.secondary)
            HStack {
                serialPicker
                Button(busy ? "Working…" : "Preview") { run { lines = try await model.engine("preview", ["serial": serial], as: PreviewResult.self).lines } }
                    .disabled(serial.isEmpty || busy)
            }
            ScrollView {
                VStack(alignment: .leading, spacing: 2) {
                    ForEach(Array(lines.enumerated()), id: \.offset) { _, line in
                        Text(line.text).font(.system(.caption, design: .monospaced))
                            .foregroundStyle(line.kind == "warn" || line.kind == "error" ? .orange : .primary)
                    }
                }.frame(maxWidth: .infinity, alignment: .leading).textSelection(.enabled)
            }
        }
    }

    private var redateTab: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Stamps the 5320.23 (every responsible person's, and the CLEO copies) with another signature date.").foregroundStyle(.secondary)
            serialPicker
            HStack {
                TextField("MM/DD/YYYY", text: $date).textFieldStyle(DeskTextFieldStyle()).frame(width: 140)
                Button(busy ? "Working…" : "Regenerate") {
                    run {
                        let r = try await model.engine("redate", ["serial": serial, "date": date], as: Redated.self)
                        message = r.written.map { "Wrote \($0)" }
                        if !r.problems.isEmpty { error = r.problems.joined(separator: "\n") }
                    }
                }.disabled(serial.isEmpty || busy)
            }
        }
    }

    private var refileTab: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Files a disapproved or already filed item again: a NEW application. You confirm that in the next step.").foregroundStyle(.secondary)
            if refile.isEmpty {
                Text("Nothing is marked filed or disapproved.").foregroundStyle(.secondary)
            } else {
                List(refile) { item in
                    HStack {
                        Text(item.serial).font(.system(.body, design: .monospaced)).frame(width: 140, alignment: .leading)
                        Text("caliber \(item.caliber)").frame(width: 110, alignment: .leading)
                        StatusBadge(status: item.status)
                        if !item.application.isEmpty { Text("#\(item.application)").foregroundStyle(.secondary) }
                        Spacer()
                        Button("File again…") {
                            dismiss()
                            DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { model.openFiling([item.serial], force: true) }
                        }
                    }
                }
            }
        }
    }

    private var backupTab: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Makes the records backup now, and copies everything to your backup folder if one is set (Settings).").foregroundStyle(.secondary)
            Button(busy ? "Backing up…" : "Back up now") {
                run {
                    let r = try await model.engine("backup_now", as: BackupResult.self)
                    if !r.error.isEmpty { error = r.error; return }
                    message = [r.records.isEmpty ? "Records unchanged since the last backup." : "Records backup: \(r.records)"]
                    if r.folder == "ok" { message.append("Backup folder: \(r.copied_files) file(s) copied.") }
                    if r.folder == "missing" { error = "Your backup folder isn't reachable (a disconnected drive?)." }
                }
            }.disabled(busy)
        }
    }

    private func run(_ work: @escaping () async throws -> Void) {
        busy = true; error = nil; message = []
        Task {
            do { try await work() } catch { self.error = error.localizedDescription }
            busy = false
        }
    }
}

private struct NfaCheck: Decodable { let errors: [String: String]; let server_problem: String }
private struct NfaAdded: Decodable { let added: String }

/// Add an SBR, SBS or AOW made from a receiver that already has a serial: everything from its markings.
struct NfaAddSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var f: [String: String] = ["type": "SHORT BARRELED RIFLE", "mfr_country": "UNITED STATES"]
    @State private var errors: [String: String] = [:]
    @State private var serverProblem = ""
    @State private var saving = false
    @State private var error: String?
    @State private var check: Task<Void, Never>?

    private let kinds = ["SHORT BARRELED RIFLE", "SHORT BARRELED SHOTGUN", "ANY OTHER WEAPON"]
    private var unit: String { f["type"] == "SHORT BARRELED SHOTGUN" ? "Gauge" : "Caliber" }
    private var filled: Bool {
        ["serial_number", "mfr_name", "mfr_address", "model", "caliber", "barrel_length", "overall_length"]
            .allSatisfy { !(f[$0] ?? "").trimmingCharacters(in: .whitespaces).isEmpty }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Add an SBR, SBS or AOW").font(.title2.bold())
            Text("Everything comes from the receiver's markings: model and serial exactly as engraved, ONE caliber. When you file, the manufacturer is found in eForms' list by name.")
                .foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            if !serverProblem.isEmpty { Text(serverProblem).foregroundStyle(.red) }
            Form {
                Picker("Type", selection: binding("type")) { ForEach(kinds, id: \.self) { Text($0.capitalized).tag($0) } }
                field("serial_number", "Serial number", "exactly as engraved")
                field("mfr_name", "Manufacturer", "as marked, e.g. AERO PRECISION")
                field("mfr_address", "City and state", "as marked, e.g. TACOMA, WA")
                field("mfr_country", "Country", "")
                field("model", "Model", "as engraved; none marked: the maker's model name, or N/A")
                field("caliber", unit, "one only, e.g. 5.56 or 12")
                field("barrel_length", "Barrel length (in)", "bolt closed, rod to the bolt face")
                field("overall_length", "Overall length (in)", "stock fully extended")
                field("description", "Description", "optional, 120 max; MULTI receiver: RECEIVER MARKED MULTI")
                HStack {
                    field("photo", "Markings photo", "optional JPG/PDF up to 3 MB")
                    Button("Choose…") {
                        let panel = NSOpenPanel()
                        panel.allowedContentTypes = [.jpeg, .png, .pdf]
                        if panel.runModal() == .OK, let url = panel.url { f["photo"] = url.path; recheck() }
                    }
                }
                if let other = errors["other"] { Text(other).foregroundStyle(.red) }
            }.formStyle(.grouped)
            if let error { Text(error).foregroundStyle(.red) }
            HStack {
                Spacer()
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction)
                Button(saving ? "Adding…" : "Add to the queue") { Task { await add() } }
                    .buttonStyle(.borderedProminent)
                    .disabled(!filled || !errors.isEmpty || !serverProblem.isEmpty || saving)
            }
        }
        .padding(24).frame(width: 700, height: 720)
        .task { recheck() }
    }

    private func binding(_ key: String) -> Binding<String> {
        Binding(get: { f[key] ?? "" }, set: { f[key] = $0; recheck() })
    }

    private func field(_ key: String, _ label: String, _ hint: String) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            TextField(label, text: binding(key), prompt: Text(hint))
            if let e = errors[key], !(f[key] ?? "").isEmpty || key == "serial_number" && !(f[key] ?? "").isEmpty {
                Text(e).font(.caption).foregroundStyle(.red)
            }
        }
    }

    private func recheck() {
        check?.cancel()
        let params: [String: Any] = f
        check = Task {
            try? await Task.sleep(for: .milliseconds(300))
            guard !Task.isCancelled else { return }
            if let r = try? await model.engine("nfa_preview", params, as: NfaCheck.self), !Task.isCancelled {
                errors = r.errors.filter { key, _ in key == "type" || key == "other" || !(f[key] ?? "").isEmpty }
                serverProblem = r.server_problem
            }
        }
    }

    private func add() async {
        saving = true; error = nil
        do {
            let r = try await model.engine("nfa_add", f, as: NfaAdded.self)
            model.didWrite("Added \(r.added)")
            dismiss()
        } catch { self.error = error.localizedDescription }
        saving = false
    }
}


private struct UpdateInfo: Decodable {
    let current: String
    let latest: String
    let newer: Bool
    let notes: String
    let blockers: [String]
    let kind: String
}
private struct Updated: Decodable { let version: String; let packages: Bool; let server_api: Bool }

/// New versions of the helper (the Python engine in the project folder): what's new, then update on a deliberate click.
struct UpdatePane: View {
    @EnvironmentObject var model: AppModel
    @State private var info: UpdateInfo?
    @State private var busy = false
    @State private var confirm = false
    @State private var done: Updated?
    @State private var error: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text(info.map { "You have \($0.current)" + ($0.latest.isEmpty ? "" : ", newest is \($0.latest)") } ?? "Checking…")
                Spacer()
                Button(busy ? "Asking GitHub…" : "Check now") { Task { await load(force: true) } }.disabled(busy)
            }
            if let info, info.newer, done == nil {
                ScrollView {
                    Text((try? AttributedString(markdown: info.notes, options: .init(interpretedSyntax: .inlineOnlyPreservingWhitespace)))
                         ?? AttributedString(info.notes))
                        .frame(maxWidth: .infinity, alignment: .leading).textSelection(.enabled)
                }.frame(maxHeight: 220).padding(10).background(.quaternary.opacity(0.3), in: RoundedRectangle(cornerRadius: 8))
                ForEach(info.blockers, id: \.self) { Text("Not now: \($0)").foregroundStyle(.orange) }
                Text("Your settings, inventory, templates and filing records (data, forms, out) aren't touched."
                     + (info.kind == "git" ? " This folder was set up with Git: git moves it to the released version."
                                           : " Replaced files are kept in .update-backup."))
                    .font(.caption).foregroundStyle(.secondary)
                Button("Update to \(info.latest)…") { confirm = true }
                    .buttonStyle(.borderedProminent).disabled(busy || !info.blockers.isEmpty)
            } else if let info, !info.latest.isEmpty, done == nil {
                Label("You have the newest version.", systemImage: "checkmark.circle").foregroundStyle(.green)
            } else if let info, info.latest.isEmpty {
                Text("Couldn't ask GitHub for the newest version (offline?). Try again later.").foregroundStyle(.orange)
            }
            if let done {
                Label("Updated to \(done.version)." + (done.packages ? " Python packages and Chromium were updated too." : ""),
                      systemImage: "checkmark.circle.fill").foregroundStyle(.green)
                if done.server_api { Text("Your inventory server needs this update too (see server/README.md).").foregroundStyle(.orange) }
                Text("The Mac app itself is separate: rebuild it from macos/ if the release notes mention it.").font(.caption).foregroundStyle(.secondary)
            }
            if let error { Text(error).foregroundStyle(.red).textSelection(.enabled) }
        }
        .task { await load(force: false) }
        .alert("Update to \(info?.latest ?? "")?", isPresented: $confirm) {
            Button("Cancel", role: .cancel) {}
            Button("Update") { Task { await apply() } }
        }
    }

    private func load(force: Bool) async {
        busy = true; error = nil
        do { info = try await model.engine("update_info", ["force": force], as: UpdateInfo.self) }
        catch { self.error = error.localizedDescription }
        busy = false
    }

    private func apply() async {
        busy = true; error = nil
        do { done = try await model.engine("update_apply", as: Updated.self); model.loadOverview() }
        catch { self.error = error.localizedDescription }
        busy = false
    }
}
