import AppKit
import SwiftUI

struct BoardView: View {
    @EnvironmentObject var model: AppModel
    @FocusState private var searchFocused: Bool
    @State private var sortOrder: [KeyPathComparator<InventoryItem>] = []
    @State private var tableMode = false
    @State private var selection: Set<String> = []
    @State private var presentedItem: InventoryItem?
    @State private var confirmRemove = false
    @State private var removing = false
    private let statuses = ["Queued", "Pending", "Approved", "Built", "Needs attention"]

    private var visibleItems: [InventoryItem] {
        model.snapshot.items.filter {
            ($0.matches(model.search) || $0.displayModel.localizedCaseInsensitiveContains(model.search)) &&
            (model.filter == "All" || $0.pipelineStatus == model.filter)
        }
    }
    private var selectedItems: [InventoryItem] { model.snapshot.items.filter { selection.contains($0.id) && $0.pipelineStatus == "Queued" } }
    private var serials: [String] { selectedItems.map(\.serial) }
    private var pending: [InventoryItem] { model.snapshot.items.filter { $0.pipelineStatus == "Pending" } }
    private var locked: Bool { model.running || removing }

    var body: some View {
        VStack(alignment: .leading, spacing: 20) {
            header
            summary
            NextSteps()
            controls
            if tableMode { inventoryTable } else { board }
            HStack {
                Text("\(model.snapshot.items.count) items\(model.trustName.isEmpty ? "" : " · " + model.trustName)")
                Spacer()
                Label(model.snapshot.remote ? "Server snapshot" : "Your inventory stays on this Mac", systemImage: model.snapshot.remote ? "server.rack" : "lock")
            }.font(.caption).foregroundStyle(.secondary)
        }
        .padding(26)
        .background(Color(nsColor: .windowBackgroundColor))
        .safeAreaInset(edge: .bottom) { if !selectedItems.isEmpty { selectionBar.padding(.bottom, 12) } }
        .disabled(locked)
        .popover(item: $presentedItem) { item in
            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    Text(item.serial).font(.system(.title3, design: .monospaced).bold())
                    Text(item.displayModel).foregroundStyle(.secondary)
                    Text(item.pipelineStatus).font(.headline)
                    if !item.filed.isEmpty { LabeledContent("Filed", value: item.filed) }
                    if !item.approved.isEmpty { LabeledContent("Approved", value: item.approved) }
                    if !item.application.isEmpty { LabeledContent("Application", value: InventoryItem.masked(item.application)) }
                    if !item.conditions.isEmpty { Text(item.conditions).font(.caption) }
                    Divider()
                    ItemActions(item: model.snapshot.items.first { $0.id == item.id } ?? item)
                    if !item.pdf.isEmpty {
                        Button("Open approval PDF") { openPDF(item) }
                    }
                    attentionAction(item)
                }.padding(20)
            }.frame(width: 330, height: 420)
        }
        .confirmationDialog("Remove \(selectedItems.count) queued items?", isPresented: $confirmRemove) {
            Button("Remove", role: .destructive) { removeSelected() }
            Button("Cancel", role: .cancel) {}
        } message: { Text("These items have not been filed. This removes them from your queue.") }
        .onChange(of: model.snapshot.items) { _, items in
            selection.formIntersection(Set(items.filter { $0.pipelineStatus == "Queued" }.map(\.id)))
            if let item = presentedItem, !items.contains(where: { $0.id == item.id }) { presentedItem = nil }
        }
    }

    private var header: some View {
        HStack {
            VStack(alignment: .leading, spacing: 7) {
                Text("YOUR WORKSPACE").font(.system(size: 9, weight: .semibold)).tracking(1.4).foregroundStyle(.secondary)
                Text("The pipeline").font(.system(size: 28, weight: .semibold))
                Text("From first serial to finished build. Everything in its place.").font(.callout).foregroundStyle(.secondary)
            }
            Spacer()
            Button { model.exportInventory() } label: { Label("Export", systemImage: "square.and.arrow.down") }
            Menu {
                Button("Check setup") { model.showSetup = true }
                Button("Advanced…") { model.showAdvanced = true }
                Button("Back up records") { backUp() }
                Divider()
                Button("Install / repair dependencies") { model.start(.install) }
            } label: { Image(systemName: "ellipsis") }.menuStyle(.borderlessButton).frame(width: 28)
        }
    }
    private var summary: some View {
        VStack(spacing: 16) {
            HStack(spacing: 20) {
                chip("\(model.snapshot.items.filter { $0.pipelineStatus == "Queued" }.count) ready to file", color: .blue)
                chip("\(pending.count) pending" + (pending.compactMap(\.filingAge).max().map { " · \($0) days" } ?? ""), color: .orange)
                chip("\(model.snapshot.items.filter { $0.pipelineStatus == "Approved" }.count) ready to build", color: .green)
                Spacer(minLength: 0)
                if model.snapshot.remote {
                    Text(model.snapshot.seen.isEmpty ? "Server snapshot · not synced yet" : "Last synced \(model.snapshot.seen)")
                } else if let date = model.lastRefreshed {
                    Text("Last checked \(date.formatted(date: .abbreviated, time: .shortened))")
                } else { Text("Not checked yet") }
            }.font(.caption).foregroundStyle(.secondary)
            Divider()
        }
    }
    private func chip(_ title: String, color: Color) -> some View {
        HStack(spacing: 6) { Circle().fill(color).frame(width: 6, height: 6); Text(title) }
    }
    private var controls: some View {
        HStack(spacing: 10) {
            Picker("View", selection: $tableMode) {
                Label("Board", systemImage: "rectangle.split.3x1").tag(false)
                Label("Table", systemImage: "list.bullet").tag(true)
            }.pickerStyle(.segmented).labelsHidden().frame(width: 160)
            Picker("Status", selection: $model.filter) {
                Text("All statuses").tag("All")
                ForEach(statuses, id: \.self) { Text($0).tag($0) }
            }.labelsHidden().frame(width: 155)
            Spacer()
            HStack {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                TextField("Search items", text: $model.search)
                    .textFieldStyle(.plain).focused($searchFocused)
                    .accessibilityLabel("Search items")
                Text("⌘F").font(.caption2).foregroundStyle(.tertiary)
            }.padding(8).frame(width: 210)
                .background(.background, in: RoundedRectangle(cornerRadius: 7))
                .overlay(RoundedRectangle(cornerRadius: 7).stroke(searchFocused ? Color.accentColor : Color(nsColor: .separatorColor)))
                .background {
                    Button("Search items") { searchFocused = true }
                        .keyboardShortcut("f", modifiers: .command).hidden()
                }
        }
    }
    private var boardStatuses: [String] {
        statuses.filter { $0 != "Needs attention" || model.snapshot.items.contains { $0.pipelineStatus == "Needs attention" } }
    }
    private var board: some View {
        GeometryReader { geometry in
            let count = CGFloat(boardStatuses.count)
            let laneWidth = max(170, (geometry.size.width - 12 * (count - 1)) / count)
            ScrollView(.horizontal) {
                HStack(alignment: .top, spacing: 12) {
                    ForEach(boardStatuses, id: \.self) { status in
                        lane(status).frame(width: laneWidth)
                    }
                }.frame(height: geometry.size.height, alignment: .top)
            }
        }.frame(maxHeight: .infinity)
    }
    private func lane(_ status: String) -> some View {
        let items = visibleItems.filter { $0.pipelineStatus == status }
        return VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 7) {
                Circle().fill(status == "Needs attention" ? Color.orange : Color.secondary).frame(width: 6, height: 6)
                Text(status).fontWeight(.semibold)
                Text(items.count.formatted()).foregroundStyle(.secondary)
                Spacer(minLength: 0)
            }.font(.caption).padding(.horizontal, 4).padding(.top, 6)
            ScrollView {
                LazyVStack(spacing: 9) {
                    ForEach(items) { item in card(item) }
                    if items.isEmpty {
                        Text(model.search.isEmpty && model.filter == "All" ? emptyText(status) : "No matching items")
                            .font(.caption).foregroundStyle(.secondary).multilineTextAlignment(.center)
                            .frame(maxWidth: .infinity).padding(.vertical, 28)
                    }
                    if status == "Queued" {
                        Menu { addActions } label: { Label("Add items", systemImage: "plus") }
                            .frame(maxWidth: .infinity).padding(.vertical, 8)
                    }
                }
            }
        }.padding(8).frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(status == "Needs attention" ? Color.orange.opacity(0.06) : Color.primary.opacity(0.035), in: RoundedRectangle(cornerRadius: 9))
            .overlay(RoundedRectangle(cornerRadius: 9).stroke(.quaternary))
    }
    private func card(_ item: InventoryItem) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(alignment: .top) {
                Button { presentedItem = item } label: {
                    VStack(alignment: .leading, spacing: 5) {
                        Text(item.serial).font(.system(.callout, design: .monospaced).weight(.semibold)).foregroundStyle(.primary)
                        Text(item.displayModel).font(.caption).foregroundStyle(.secondary)
                        Text("\(item.caliber) · \(item.length.isEmpty ? "—" : item.length + "″") OAL").font(.system(size: 10)).foregroundStyle(.secondary)
                    }.frame(maxWidth: .infinity, alignment: .leading).contentShape(Rectangle())
                }.buttonStyle(.plain)
                if item.pipelineStatus == "Queued" {
                    Toggle("Select \(item.serial)", isOn: Binding(get: { selection.contains(item.id) }, set: { if $0 { selection.insert(item.id) } else { selection.remove(item.id) } }))
                        .toggleStyle(.checkbox).labelsHidden()
                }
            }
            if item.pipelineStatus != "Queued" {
                Divider()
                if item.pipelineStatus == "Pending" {
                    Label(item.filingAge.map { "Filed \($0) days ago" } ?? (item.filed.isEmpty ? "Filed · date unavailable" : "Filed \(item.filed)"), systemImage: "clock")
                        .font(.system(size: 10)).foregroundStyle(.secondary)
                } else if item.status == "approved" {
                    Label(item.built ? "Built" : "Approved \(item.approved.isEmpty ? "· date unavailable" : item.approved)", systemImage: "checkmark.circle")
                        .font(.system(size: 10)).foregroundStyle(.green)
                    if !item.built { Button("Record build →") { presentedItem = item }.buttonStyle(.plain).font(.caption).foregroundStyle(.green) }
                } else { attentionAction(item) }
            }
        }.padding(10).frame(maxWidth: .infinity, alignment: .leading)
            .background(.background, in: RoundedRectangle(cornerRadius: 6))
            .overlay(RoundedRectangle(cornerRadius: 6).stroke(selection.contains(item.id) ? Color.accentColor : Color.primary.opacity(0.1)))
    }
    private var inventoryTable: some View {
        Table(visibleItems.sorted(using: sortOrder), selection: $selection, sortOrder: $sortOrder) {
            TableColumn("Serial", value: \.serial) { item in
                Button(item.serial) { presentedItem = item }.buttonStyle(.plain).font(.system(.body, design: .monospaced))
            }.width(min: 100, ideal: 140)
            TableColumn("Model", value: \.displayModel)
            TableColumn("Caliber", value: \.caliber).width(65)
            TableColumn("OAL", value: \.sortableLength) { Text($0.length) }.width(65)
            TableColumn("Status", value: \.pipelineStatus)
            TableColumn("Filed", value: \.filedSortDate) { Text($0.filed) }
            TableColumn("Approved", value: \.approvedSortDate) { Text($0.approved) }
            TableColumn("Actions") { item in
                if item.pipelineStatus == "Approved" { Button("Record build") { presentedItem = item } }
                else if item.pipelineStatus == "Needs attention" { attentionAction(item) }
                else { Button("Details") { presentedItem = item } }
            }
        }.contextMenu(forSelectionType: String.self) { ids in
            if ids.count == 1, let item = model.snapshot.items.first(where: { ids.contains($0.id) }) {
                Button("Details…") { presentedItem = item }
            }
        } primaryAction: { ids in
            if let item = model.snapshot.items.first(where: { ids.contains($0.id) }) { presentedItem = item }
        }
        .overlay { if visibleItems.isEmpty { ContentUnavailableView("No matching items", systemImage: "tray", description: Text("Add items or change the search and status filter.")) } }
    }
    @ViewBuilder private var addActions: some View {
        Button("Suppressor…") { model.showAdd = true }
        Button("From a preset…") { model.showPresets = true }
        Button("SBR / SBS / AOW…") { model.showNfaAdd = true }
    }
    @ViewBuilder private func attentionAction(_ item: InventoryItem) -> some View {
        if item.status == "pending" {
            Text("Run interrupted").font(.caption).foregroundStyle(.orange)
            Button("Resolve →") { presentedItem = nil; model.showResolve = true }.font(.caption)
        } else if item.status == "disapproved" {
            Text("Disapproved").font(.caption).foregroundStyle(.orange)
            Button("Re-file →") { presentedItem = nil; model.openFiling([item.serial], force: true) }.font(.caption)
        }
    }
    private var selectionBar: some View {
        HStack(spacing: 12) {
            Text("\(selectedItems.count) selected").font(.callout).foregroundStyle(.secondary)
            Button("File \(selectedItems.count) Form 1s") { model.openFiling(serials) }.buttonStyle(.borderedProminent)
            Button("Practice run") { model.jobPreselect = serials; model.browserJob = .practice }.disabled(selectedItems.count != 1)
            Button { confirmRemove = true } label: { Label("Remove", systemImage: "trash") }.help("Remove selected queued items")
            Button { selection.removeAll() } label: { Image(systemName: "xmark") }.buttonStyle(.plain).help("Clear selection")
        }.padding(12).background(.regularMaterial, in: RoundedRectangle(cornerRadius: 12))
            .overlay(RoundedRectangle(cornerRadius: 12).stroke(.quaternary)).shadow(color: .black.opacity(0.08), radius: 8, y: 3)
    }
    private func emptyText(_ status: String) -> String {
        switch status {
        case "Queued": "Your next Form 1 starts here."
        case "Pending": "No applications waiting on ATF."
        case "Approved": "Approvals ready to build appear here."
        case "Built": "Completed builds appear here."
        default: "Nothing needs attention."
        }
    }
    private func openPDF(_ item: InventoryItem) {
        let url = item.pdf.hasPrefix("/") ? URL(fileURLWithPath: item.pdf) : model.workspace?.appendingPathComponent(item.pdf)
        if let url { NSWorkspace.shared.open(url) }
    }
    private func removeSelected() {
        let targets = serials
        removing = true
        Task {
            var removed = 0
            do {
                for serial in targets {
                    _ = try await model.engine("remove", ["serial": serial], as: Ignored.self)
                    removed += 1
                }
            } catch { model.error = error.localizedDescription }
            selection.removeAll()
            if removed > 0 { model.didWrite("Removed \(removed) queued items") }
            removing = false
        }
    }
    private func backUp() {
        Task {
            do {
                struct Backup: Decodable { let records: String; let error: String }
                let result = try await model.engine("backup_now", as: Backup.self)
                if !result.error.isEmpty { model.error = result.error }
                else { model.didWrite(result.records.isEmpty ? "Backup checked; no records to copy" : "Backed up records: \(result.records)") }
            } catch { model.error = error.localizedDescription }
        }
    }
}
