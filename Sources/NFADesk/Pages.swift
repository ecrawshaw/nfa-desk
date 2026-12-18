import AppKit
import QuickLook
import SwiftUI

private struct LibraryHeader<Actions: View>: View {
    let eyebrow: String
    let title: String
    let subtitle: String
    @ViewBuilder var actions: Actions

    var body: some View {
        HStack(alignment: .center, spacing: 20) {
            VStack(alignment: .leading, spacing: 7) {
                Text(eyebrow.uppercased()).font(.caption.weight(.semibold)).tracking(1.4).foregroundStyle(.secondary)
                Text(title).font(.largeTitle.bold())
                Text(subtitle).foregroundStyle(.secondary)
            }
            Spacer(minLength: 12)
            actions
        }.padding(.bottom, 12)
    }
}

private struct LibraryHeading: View {
    let title: String
    let count: Int
    var body: some View {
        HStack {
            Text(title.uppercased()).tracking(1)
            Text("\(count)").monospacedDigit()
        }.font(.caption.weight(.semibold)).foregroundStyle(.secondary).padding(.top, 12)
    }
}

struct ApprovalsPage: View {
    @EnvironmentObject var model: AppModel
    @State private var buildItem: InventoryItem?
    private var approved: [InventoryItem] { model.snapshot.items.filter { $0.status == "approved" && !$0.built } }
    private var built: [InventoryItem] { model.snapshot.items.filter { $0.status == "approved" && $0.built } }
    private var waiting: [InventoryItem] { model.snapshot.items.filter { $0.status == "filed" } }

    private var newlyApproved: [InventoryItem] {
        guard model.lastApprovals != nil else { return [] }
        return model.snapshot.items.filter { $0.status == "approved" && !model.lastApprovalsBaseline.contains($0.serial) }
    }
    private var subtitle: String {
        let checked: String
        if let date = model.lastApprovalsAt {
            checked = "Last checked " + date.formatted(.dateTime.month(.abbreviated).day().hour().minute())
        } else if !model.snapshot.seen.isEmpty {
            checked = "Last checked " + model.snapshot.seen
        } else {
            checked = "Not checked yet"
        }
        return [checked, model.trustName].filter { !$0.isEmpty }.joined(separator: " · ")
    }
    private var resultTitle: String {
        switch newlyApproved.count {
        case 0: return "No new approvals"
        case 1: return "One new approval. A little closer."
        case 2: return "Two new approvals. A little closer."
        default: return "\(newlyApproved.count) new approvals. A little closer."
        }
    }

    var body: some View {
        ScrollViewReader { scroll in
            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    LibraryHeader(eyebrow: "eForms dashboard", title: "Approval check",
                                  subtitle: subtitle) {
                        Button { model.browserJob = .approvals } label: { Label("Check approvals", systemImage: "arrow.clockwise") }
                            .buttonStyle(.borderedProminent).tint(.blue).disabled(!model.ready || model.running || model.activeRun != nil)
                    }
                    if let report = model.lastApprovals {
                        resultBanner
                        newlyApprovedTable
                        DisclosureGroup("All approvals on eForms") {
                            ApprovalsReportView(report: report)
                        }
                    }
                    nextUp {
                        withAnimation { scroll.scrollTo("approved-items", anchor: .top) }
                    }
                    approvalSection("Approved · ready to build", items: approved)
                        .id("approved-items")
                    approvalSection("Approved and built", items: built)
                    LibraryHeading(title: "Still at ATF", count: waiting.count)
                    if waiting.isEmpty { empty("No applications are waiting on ATF.") }
                    else {
                        Table(waiting) {
                            TableColumn("Item") { item in itemLabel(item) }
                            TableColumn("Application", value: \.application)
                            TableColumn("Filed") { item in Text(dateText(item.filed)) }
                            TableColumn("Pending") { item in Text(daysWaiting(item.filed)).monospacedDigit() }
                        }.frame(height: tableHeight(waiting.count))
                            .font(.callout)
                            .tableStyle(.inset(alternatesRowBackgrounds: true))
                    }
                    if model.lastApprovalsAt != nil {
                        Label("Browser session ended securely. No credentials were stored.", systemImage: "lock")
                            .font(.caption).foregroundStyle(.secondary).padding(.top, 24)
                    }
                }.padding(28)
            }
            .background(Color(nsColor: .windowBackgroundColor))
        }
        .sheet(item: $buildItem) { item in
            VStack(alignment: .leading, spacing: 20) {
                Text("Record build").font(.title2.bold())
                itemLabel(item)
                ItemActions(item: item).environmentObject(model)
                HStack { Spacer(); Button("Done") { buildItem = nil } }
            }.padding(24).frame(width: 460)
        }
    }

    private var resultBanner: some View {
        HStack(spacing: 16) {
            Image(systemName: "checkmark.circle").font(.title2).foregroundStyle(.green)
                .padding(14).background(.green.opacity(0.08), in: Circle())
            VStack(alignment: .leading, spacing: 6) {
                Text(resultTitle).font(.title3.bold())
                Text(newlyApproved.isEmpty
                     ? "No additional items in your inventory are approved."
                     : "\(newlyApproved.count) newly approved \(newlyApproved.count == 1 ? "item is" : "items are") recorded in your inventory.")
                    .font(.callout).foregroundStyle(.secondary)
            }
            Spacer()
            Button("View inventory", systemImage: "arrow.right") { model.section = .inventory }
        }
        .padding(20).background(.green.opacity(0.06), in: RoundedRectangle(cornerRadius: 12))
        .overlay(RoundedRectangle(cornerRadius: 12).stroke(.green.opacity(0.18)))
    }

    private var newlyApprovedTable: some View {
        VStack(alignment: .leading, spacing: 10) {
            LibraryHeading(title: "Newly approved", count: newlyApproved.count)
            if newlyApproved.isEmpty { empty("No new approvals found in this check.") }
            else {
                Table(newlyApproved) {
                    TableColumn("Item") { item in itemLabel(item) }
                    TableColumn("Application number") { item in Text(dateText(item.application)) }
                    TableColumn("Filed") { item in Text(dateText(item.filed)) }
                    TableColumn("Approved") { item in Text(dateText(item.approved)) }
                    TableColumn("Approval PDF") { item in
                        if !item.pdf.isEmpty {
                            Button("Open PDF", systemImage: "doc.richtext") {
                                openDocument(item.pdf, workspace: model.workspace)
                            }.buttonStyle(.link).tint(.secondary)
                        } else { Text("—").foregroundStyle(.secondary) }
                    }
                }.frame(height: tableHeight(newlyApproved.count))
                    .font(.callout).tableStyle(.inset(alternatesRowBackgrounds: true))
            }
        }
    }

    private func nextUp(openApproved: @escaping () -> Void) -> some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("Next up").font(.headline)
            if !waiting.isEmpty {
                HStack {
                    VStack(alignment: .leading, spacing: 5) {
                        Text("Prepare CLEO copies").fontWeight(.medium)
                        Text("\(waiting.count) filed \(waiting.count == 1 ? "application is" : "applications are") ready for notification packets.")
                            .font(.caption).foregroundStyle(.secondary)
                    }
                    Spacer()
                    Button("Make packets", systemImage: "arrow.right") { model.section = .cleoPackets }
                }
                Divider()
            }
            HStack {
                VStack(alignment: .leading, spacing: 5) {
                    Text("Record your builds").fontWeight(.medium)
                    Text("\(approved.count) approved \(approved.count == 1 ? "item" : "items") ready to build. Mark each item built when the work is complete.")
                        .font(.caption).foregroundStyle(.secondary)
                }
                Spacer()
                Button("Open approved items", action: openApproved)
            }
        }.padding(20).background(.background, in: RoundedRectangle(cornerRadius: 12))
            .overlay(RoundedRectangle(cornerRadius: 12).stroke(.separator))
    }

    @ViewBuilder private func approvalSection(_ title: String, items: [InventoryItem]) -> some View {
        LibraryHeading(title: title, count: items.count)
        if items.isEmpty { empty("No items in this group.") }
        else {
            Table(items) {
                TableColumn("Item") { item in itemLabel(item) }
                TableColumn("Filed") { item in Text(dateText(item.filed)) }
                TableColumn("Approved") { item in Text(dateText(item.approved)) }
                TableColumn("Application", value: \.application)
                TableColumn("Actions") { item in
                    HStack {
                        Button { openDocument(item.pdf, workspace: model.workspace) } label: {
                            Label("Open approval PDF", systemImage: "doc.richtext")
                        }.buttonStyle(.link).tint(.secondary).disabled(item.pdf.isEmpty)
                        if !item.built && item.id.hasPrefix("inventory:") {
                            Button("Record build…") { buildItem = item }
                                .buttonStyle(.link).tint(.secondary).disabled(model.running)
                        }
                    }
                }.width(min: 270, ideal: 290)
            }.frame(height: tableHeight(items.count))
                .font(.callout).tableStyle(.inset(alternatesRowBackgrounds: true))
        }
    }
}

struct CleoPacketsPage: View {
    @EnvironmentObject var model: AppModel
    @State private var picked: Set<String> = []
    private var filed: [InventoryItem] { model.snapshot.items.filter { $0.status == "filed" } }
    private var selected: [String] { filed.filter { picked.contains($0.serial) }.map(\.serial) }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                LibraryHeader(eyebrow: "After filing", title: "CLEO packets",
                              subtitle: "Prepare the copies. Generating a packet does not send it.") {
                    Button {
                        model.jobPreselect = selected
                        model.browserJob = .cleoPackets
                    } label: { Label("Make packets", systemImage: "envelope") }
                        .buttonStyle(.borderedProminent).tint(.blue)
                        .disabled(selected.isEmpty || !model.ready || model.running || model.activeRun != nil)
                }
                LibraryHeading(title: "Filed applications", count: filed.count)
                if filed.isEmpty { empty("No filed applications are ready for packets.") }
                else {
                    Toggle("Select all filed items", isOn: Binding(
                        get: { !filed.isEmpty && selected.count == filed.count },
                        set: { picked = $0 ? Set(filed.map(\.serial)) : [] }
                    )).toggleStyle(.checkbox)
                    Table(filed) {
                        TableColumn("Select") { item in
                            Toggle("Select \(item.serial)", isOn: Binding(
                                get: { picked.contains(item.serial) },
                                set: { if $0 { picked.insert(item.serial) } else { picked.remove(item.serial) } }
                            )).labelsHidden().toggleStyle(.checkbox)
                        }.width(45)
                        TableColumn("Serial number", value: \.serial)
                        TableColumn("Filed") { item in Text(dateText(item.filed)) }
                        TableColumn("Application", value: \.application)
                    }.frame(height: tableHeight(filed.count))

                    Text("\(selected.count) selected · Copies use each application's filed date.")
                        .font(.caption).foregroundStyle(.secondary)
                }
                DocumentLibraryContent(group: "CLEO packets").environmentObject(model)
            }.padding(28)
        }.background(Color(nsColor: .windowBackgroundColor))
        .onChange(of: model.workspace) { _, _ in picked = [] }
    }
}

private struct LibraryPresetCatalog: Decodable {
    struct Preset: Decodable, Identifiable {
        let id: String
        let name: String
        let designer: String?
        let source: String?
        let origin: String
        let shared: Bool?
        let variants: [SubmissionPreset.Variant]

        var editable: PresetEditorSheet.Existing {
            .init(id: id, name: name, designer: designer ?? "", source: source ?? "", origin: origin, variants: variants)
        }
    }
    let presets: [Preset]
    let problems: [String]
}

private struct EditTarget: Identifiable {
    let id = UUID()
    let existing: PresetEditorSheet.Existing?
}

private struct DeletedPreset: Decodable {
    let deleted: String
    let shared: Bool
}

struct PresetsPage: View {
    @EnvironmentObject var model: AppModel
    @State private var catalog: LibraryPresetCatalog?
    @State private var error: String?
    @State private var loading = false
    @State private var editing: EditTarget?
    @State private var deleting: LibraryPresetCatalog.Preset?

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                LibraryHeader(eyebrow: "Library", title: "Presets",
                              subtitle: "One pack. A consistent starting point for every item.") {
                    HStack {
                        Button("Refresh", systemImage: "arrow.clockwise") { Task { await load() } }.disabled(loading || model.running)
                        Button("New preset", systemImage: "plus") { editing = EditTarget(existing: nil) }
                            .buttonStyle(.borderedProminent).disabled(!model.ready || model.running)
                    }
                }
                if loading { ProgressView("Loading presets…") }
                if let error { Label(error, systemImage: "exclamationmark.triangle").foregroundStyle(.red) }
                ForEach(catalog?.problems ?? [], id: \.self) { Text($0).foregroundStyle(.orange) }
                if catalog?.presets.isEmpty == true { empty("No presets found in presets/ or data/presets/.") }
                ForEach(catalog?.presets ?? []) { preset in
                    VStack(alignment: .leading, spacing: 16) {
                        HStack {
                            Label(preset.name, systemImage: "square.grid.2x2").font(.title3.bold())
                            Spacer()
                            Text(preset.origin == "shared" ? "Shared" : preset.shared == true ? "Yours (replaces shared)" : "Yours")
                                .font(.caption).foregroundStyle(.secondary)
                            Menu {
                                Button("Edit…") { editing = EditTarget(existing: preset.editable) }
                                if preset.origin == "yours" {
                                    Button(preset.shared == true ? "Delete my copy…" : "Delete…", role: .destructive) { deleting = preset }
                                }
                            } label: { Image(systemName: "ellipsis.circle") }
                                .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize()
                                .accessibilityLabel("More for \(preset.name)").disabled(!model.ready || model.running)
                            Button("Use preset…") {
                                model.presetPreselect = preset.id
                                model.showPresets = true
                            }.buttonStyle(.borderedProminent).disabled(!model.ready || model.running)
                        }
                        ForEach(preset.variants) { variant in
                            Divider()
                            HStack {
                                VStack(alignment: .leading, spacing: 3) {
                                    Text(variant.label).fontWeight(.medium)
                                    Text("Model: \(variant.model)").font(.caption).foregroundStyle(.secondary)
                                }
                                Spacer()
                                Text(variant.calibers.map(\.label).joined(separator: " / "))
                                Text("\(variant.overall_length)″ OAL").frame(width: 110, alignment: .trailing)
                            }
                        }
                    }.padding(20).background(.background, in: RoundedRectangle(cornerRadius: 12))
                }
            }.padding(28)
        }.background(Color(nsColor: .windowBackgroundColor))
        .task(id: model.workspace) { await load() }
        .sheet(item: $editing) { target in
            PresetEditorSheet(existing: target.existing) { Task { await load() } }.environmentObject(model)
        }
        .confirmationDialog(deleting?.shared == true ? "Delete your copy of \(deleting?.name ?? "")?" : "Delete \(deleting?.name ?? "")?",
                            isPresented: Binding(get: { deleting != nil }, set: { if !$0 { deleting = nil } }),
                            presenting: deleting) { preset in
            Button("Delete", role: .destructive) { Task { await delete(preset) } }
        } message: { preset in
            Text(preset.shared == true ? "The shared \(preset.id) preset that comes with NFA Desk takes its place again."
                                       : "Its file in data/presets/ is removed. Items already in your queue keep their details.")
        }
    }

    private func delete(_ preset: LibraryPresetCatalog.Preset) async {
        do { _ = try await model.engine("preset_delete", ["id": preset.id], as: DeletedPreset.self) }
        catch { self.error = error.localizedDescription }
        await load()
    }

    private func load() async {
        catalog = nil
        error = nil
        loading = true
        defer { loading = false }
        do { catalog = try await model.engine("presets", as: LibraryPresetCatalog.self) }
        catch { self.error = error.localizedDescription }
    }
}

struct DocumentsPage: View {
    @EnvironmentObject var model: AppModel
    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                LibraryHeader(eyebrow: "Library", title: "Documents",
                              subtitle: "Your workspace's generated documents, saved locally.") {
                    Button("Open documents folder", systemImage: "folder") { model.reveal("out") }
                        .disabled(model.workspace == nil)
                }
                DocumentLibraryContent(group: nil).environmentObject(model)
            }.padding(28)
        }.background(Color(nsColor: .windowBackgroundColor))
    }
}

private struct DocumentCatalog: Decodable {
    struct Document: Decodable, Identifiable {
        let path: String
        let name: String
        let relative: String
        let group: String
        let modified: Double
        let key: String?
        let serials: [String]?
        var mailed: Bool?
        var id: String { path }
    }
    let folder: String
    var files: [Document]
}

private struct DocumentLibraryContent: View {
    @EnvironmentObject var model: AppModel
    let group: String?
    @State private var catalog: DocumentCatalog?
    @State private var error: String?
    @State private var loading = false
    @State private var saving: Set<String> = []
    @State private var quickLook: URL?
    private var groups: [String] { group.map { [$0] } ?? ["Approved PDFs", "5320.23 copies", "CLEO packets", "Exports", "Other documents"] }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack {
                Text(group == nil ? "DOCUMENT LIBRARY" : "PACKETS ALREADY MADE").font(.caption.weight(.semibold)).tracking(1).foregroundStyle(.secondary)
                Spacer()
                Button("Refresh", systemImage: "arrow.clockwise") { Task { await load() } }.disabled(loading || model.running)
            }.padding(.top, 12)
            if loading { ProgressView("Reading documents…") }
            if let error { Label(error, systemImage: "exclamationmark.triangle").foregroundStyle(.red) }
            if let catalog {
                ForEach(groups, id: \.self) { title in
                    let files = catalog.files.filter { $0.group == title }
                    LibraryHeading(title: title, count: files.count)
                    if files.isEmpty { empty("No \(title.lowercased()) saved yet.") }
                    if !files.isEmpty {
                        if title == "CLEO packets" {
                            Table(files) {
                                TableColumn("Document") { documentLabel($0) }
                                TableColumn("Serial number") { file in
                                    let serials = file.serials?.joined(separator: ", ") ?? ""
                                    Text(serials.isEmpty ? "Unknown" : serials)
                                        .help(serials).textSelection(.enabled)
                                }.width(min: 95, ideal: 145)
                                TableColumn("Mailed") { file in
                                    Toggle("Mailed: \(file.name)", isOn: Binding(
                                        get: { file.mailed == true },
                                        set: { value in Task { await mark(file, mailed: value) } }
                                    )).toggleStyle(.checkbox).labelsHidden()
                                        .disabled(saving.contains(file.path) || file.key == nil)
                                }.width(55)
                                TableColumn("Modified") { modifiedLabel($0) }.width(85)
                                TableColumn("Actions") { actions($0) }.width(min: 250, ideal: 280)
                            }.frame(height: tableHeight(files.count))
                        } else {
                            Table(files) {
                                TableColumn("Document") { documentLabel($0) }
                                TableColumn("Modified") { modifiedLabel($0) }.width(110)
                                TableColumn("Actions") { actions($0) }.width(min: 280, ideal: 310)
                            }.frame(height: tableHeight(files.count))
                        }
                    }

                }
            }
        }
        .quickLookPreview($quickLook)
        .task(id: model.workspace) { await load() }
        .onChange(of: model.running) { _, running in if !running { Task { await load() } } }
        .onChange(of: model.activeRun == nil) { _, ended in if ended { Task { await load() } } }
    }

    private func modifiedLabel(_ file: DocumentCatalog.Document) -> some View {
        Text(Date(timeIntervalSince1970: file.modified), format: .dateTime.month(.abbreviated).day().year())
            .foregroundStyle(.secondary)
    }

    private func documentLabel(_ file: DocumentCatalog.Document) -> some View {
        HStack(spacing: 10) {
            Image(systemName: "doc.richtext").foregroundStyle(.secondary)
            VStack(alignment: .leading, spacing: 4) {
                Text(file.name).fontWeight(.medium).textSelection(.enabled)
                Text(file.relative).font(.caption).foregroundStyle(.secondary)
            }
        }
    }

    private func actions(_ file: DocumentCatalog.Document) -> some View {
        HStack {
            Button("Quick Look", systemImage: "eye") { quickLook = URL(fileURLWithPath: file.path) }
            Button("Open") { openDocument(file.path, workspace: model.workspace) }
            Button("Show in Finder") { NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: file.path)]) }
        }
    }

    private func mark(_ file: DocumentCatalog.Document, mailed: Bool) async {
        guard let key = file.key, saving.insert(file.path).inserted else { return }
        defer { saving.remove(file.path) }
        do {
            _ = try await model.engine("packet_mailed", ["relative": file.relative, "key": key, "mailed": mailed], as: Ignored.self)
            if let index = catalog?.files.firstIndex(where: { $0.path == file.path && $0.key == key }) {
                catalog?.files[index].mailed = mailed
            }
            error = nil
        } catch { self.error = error.localizedDescription }
    }

    private func load() async {
        let workspace = model.workspace
        catalog = nil
        error = nil
        loading = true
        defer { loading = false }
        do {
            let result = try await model.engine("documents", as: DocumentCatalog.self)
            guard model.workspace == workspace else { return }
            catalog = result
        } catch { self.error = error.localizedDescription }
    }
}

private func itemLabel(_ item: InventoryItem) -> some View {
    VStack(alignment: .leading, spacing: 4) {
        Text(item.serial).font(.callout.weight(.medium)).textSelection(.enabled)
        Text([item.model.isEmpty ? item.kind : item.model, item.caliber, item.length.isEmpty ? "" : "\(item.length)″"].filter { !$0.isEmpty }.joined(separator: " · "))
            .font(.caption).foregroundStyle(.secondary)
    }
}

private func empty(_ message: String) -> some View {
    Text(message).foregroundStyle(.secondary).padding(.vertical, 12)
}

private func dateText(_ value: String) -> String { value.isEmpty ? "—" : value }

private func daysWaiting(_ value: String) -> String {
    let formatter = DateFormatter()
    formatter.locale = Locale(identifier: "en_US_POSIX")
    for format in ["MM/dd/yyyy", "yyyy-MM-dd"] {
        formatter.dateFormat = format
        if let date = formatter.date(from: value) {
            let days = max(0, Calendar.current.dateComponents([.day], from: Calendar.current.startOfDay(for: date), to: Calendar.current.startOfDay(for: Date())).day ?? 0)
            return "\(days) \(days == 1 ? "day" : "days") waiting"
        }
    }
    return "Date unavailable"
}

private func openDocument(_ path: String, workspace: URL?) {
    guard !path.isEmpty else { return }
    let url = path.hasPrefix("/") ? URL(fileURLWithPath: path) : workspace?.appendingPathComponent(path)
    if let url { NSWorkspace.shared.open(url) }
}

private func tableHeight(_ count: Int) -> CGFloat {
    CGFloat(min(360, max(100, count * 48 + 32)))
}
