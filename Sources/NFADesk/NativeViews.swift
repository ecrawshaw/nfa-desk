import AppKit
import SwiftUI

private let accent = Color(red: 0.36, green: 0.32, blue: 0.79)

// MARK: - Add items

struct AddItemSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var kind = 0
    @State private var count = 1
    @State private var serial = ""
    @State private var caliber = ""
    @State private var length = ""
    @State private var preview: AddPreview?
    @State private var saving = false
    @State private var error: String?
    @State private var loaded = false

    private var key: String { "\(count)|\(serial)|\(caliber)|\(length)" }
    private var ready: Bool { loaded && !saving && (preview.map { $0.problems.isEmpty && !$0.serials.isEmpty } ?? false) }

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            Text("Add to the queue").font(.title2.bold())
            Picker("", selection: $kind) {
                Text("Suppressors").tag(0)
                Text("SBR, SBS or AOW").tag(1)
            }.pickerStyle(.segmented).labelsHidden()

            if kind == 1 {
                VStack(alignment: .leading, spacing: 10) {
                    Text("An SBR, SBS or AOW made from an existing receiver needs its markings: maker, city and state, model, barrel length and an optional photo.")
                        .fixedSize(horizontal: false, vertical: true)
                    Text("Have the receiver (or a clear photo of its markings) in front of you.").foregroundStyle(.secondary)
                }
                Spacer()
                HStack {
                    Spacer()
                    Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction)
                    Button("Add an SBR, SBS or AOW…") { dismiss(); DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { model.showNfaAdd = true } }.buttonStyle(.borderedProminent)
                }
            } else {
                Grid(alignment: .leadingFirstTextBaseline, horizontalSpacing: 14, verticalSpacing: 12) {
                    GridRow {
                        Text("How many").foregroundStyle(.secondary)
                        Stepper(value: $count, in: 1...100) { Text("\(count)").monospacedDigit().frame(minWidth: 28, alignment: .leading) }
                    }
                    GridRow {
                        Text(count == 1 ? "Serial number" : "First serial").foregroundStyle(.secondary)
                        TextField("e.g. A101", text: $serial).font(.system(.body, design: .monospaced))
                    }
                    GridRow {
                        Text("Caliber").foregroundStyle(.secondary)
                        TextField("e.g. 30", text: $caliber)
                    }
                    GridRow {
                        Text("Overall length").foregroundStyle(.secondary)
                        HStack { TextField("inches", text: $length).frame(width: 90); Text("in").foregroundStyle(.secondary) }
                    }
                }.textFieldStyle(DeskTextFieldStyle())

                VStack(alignment: .leading, spacing: 8) {
                    if let preview, !preview.serials.isEmpty {
                        Text(preview.serials.count == 1 ? "Will add" : "Will add \(preview.serials.count)")
                            .font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                        ScrollView(.horizontal, showsIndicators: false) {
                            HStack(spacing: 6) {
                                ForEach(preview.serials.prefix(30), id: \.self) { s in
                                    Text(s).font(.system(size: 12, design: .monospaced))
                                        .padding(.horizontal, 8).padding(.vertical, 4)
                                        .background(accent.opacity(0.1), in: Capsule())
                                }
                                if preview.serials.count > 30 { Text("…").foregroundStyle(.secondary) }
                            }
                        }
                    }
                    ForEach(preview?.problems ?? [], id: \.self) { p in
                        Label(p, systemImage: "exclamationmark.circle.fill").foregroundStyle(.red).font(.callout)
                    }
                    if let error { Label(error, systemImage: "xmark.octagon.fill").foregroundStyle(.red).font(.callout) }
                }.frame(minHeight: 60, alignment: .top)

                Spacer(minLength: 0)
                HStack {
                    Text("Select queued items in the pipeline to file.").font(.caption).foregroundStyle(.secondary)
                    Spacer()
                    Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction)
                    Button(saving ? "Adding…" : (count == 1 ? "Add" : "Add \(count)")) { Task { await save() } }
                        .keyboardShortcut(.defaultAction).buttonStyle(.borderedProminent).disabled(!ready)
                }
            }
        }
        .padding(24).frame(width: 520, height: 430)
        .task {
            if let d = try? await model.engine("add_defaults", as: AddDefaults.self) {
                serial = d.serial; caliber = d.caliber; length = d.length
            }
            loaded = true
        }
        .task(id: key) {
            guard loaded || !serial.isEmpty else { return }
            try? await Task.sleep(for: .milliseconds(250))
            guard !Task.isCancelled else { return }
            preview = try? await model.engine("add_preview", params, as: AddPreview.self)
        }
    }

    private var params: [String: Any] { ["count": count, "serial": serial, "caliber": caliber, "length": length] }

    private func save() async {
        saving = true
        error = nil
        do {
            _ = try await model.engine("add", params, as: Ignored.self)
            let what = preview?.serials ?? []
            model.didWrite(what.count == 1 ? "Added \(what[0])" : "Added \(what.first ?? "") – \(what.last ?? "") (\(what.count))")
            dismiss()
        } catch {
            self.error = error.localizedDescription
        }
        saving = false
    }
}

// MARK: - Check setup

struct SetupCheckSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var checks: [SetupCheck]?
    @State private var error: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack {
                Text("Check setup").font(.title2.bold())
                Spacer()
                if let checks {
                    let fails = checks.filter { $0.level == "fail" }.count
                    Text(fails == 0 ? "Ready to file" : "\(fails) to fix")
                        .font(.callout.weight(.semibold)).foregroundStyle(fails == 0 ? .green : .red)
                }
            }
            if let checks {
                List(checks) { c in
                    HStack(alignment: .firstTextBaseline, spacing: 10) {
                        Image(systemName: c.level == "ok" ? "checkmark.circle.fill" : c.level == "warn" ? "exclamationmark.triangle.fill" : "xmark.circle.fill")
                            .foregroundStyle(c.level == "ok" ? .green : c.level == "warn" ? .orange : .red)
                        VStack(alignment: .leading, spacing: 2) {
                            Text(c.label).fontWeight(.medium)
                            if !c.detail.isEmpty { Text(c.detail).font(.callout).foregroundStyle(.secondary).textSelection(.enabled) }
                        }
                    }.padding(.vertical, 3)
                }.listStyle(.inset)
            } else if let error {
                Label(error, systemImage: "xmark.octagon.fill").foregroundStyle(.red)
                Spacer()
            } else {
                ProgressView("Checking your files, templates and browser…").frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            HStack {
                Text("Nothing here opens eForms.").font(.caption).foregroundStyle(.secondary)
                Spacer()
                Button("Open Settings") { dismiss(); DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { model.showSettings = true } }.disabled(model.running)
                Button("Done") { dismiss() }.keyboardShortcut(.defaultAction)
            }
        }
        .padding(24).frame(width: 560, height: 520)
        .task {
            do {
                checks = try await model.engine("check_setup", as: [SetupCheck].self)
                model.setupChecks = checks ?? []
            } catch { self.error = error.localizedDescription }
        }
    }
}

// MARK: - Item actions (Inventory detail)

struct ItemActions: View {
    @EnvironmentObject var model: AppModel
    let item: InventoryItem
    @State private var serial = ""
    @State private var caliber = ""
    @State private var length = ""
    @State private var design = ""
    @State private var confirmRemove = false
    @State private var confirmClear = false
    @State private var approvalDate = ""
    @State private var confirmApproved = false
    @State private var confirmUndo = false
    @State private var working = false
    @State private var error: String?

    var changed: Bool { serial != item.serial || caliber != item.caliber || length != item.length }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            if item.status == "queued" || item.status.isEmpty {
                Text("QUEUED · NOT FILED YET").font(.system(size: 9, weight: .semibold)).tracking(0.7).foregroundStyle(.secondary)
                field("Serial", $serial, mono: true)
                field("Caliber", $caliber)
                field("Overall length (in)", $length)
                HStack {
                    Button("Save Changes") { run { _ = try await model.engine("edit", ["serial": item.serial, "changes": ["serial_number": serial, "caliber": caliber, "overall_length": length]], as: Ignored.self); model.didWrite("Updated \(serial)") } }
                        .buttonStyle(.borderedProminent).disabled(!changed || working)
                    Button("Remove…", role: .destructive) { confirmRemove = true }.disabled(working)
                }
                .confirmationDialog("Remove \(item.serial) from the queue?", isPresented: $confirmRemove) {
                    Button("Remove", role: .destructive) { run { _ = try await model.engine("remove", ["serial": item.serial], as: Ignored.self); model.selected = nil; model.didWrite("Removed \(item.serial)") } }
                } message: { Text("It hasn't been filed. Nothing is sent anywhere.") }
            } else if item.status == "approved" && item.id.hasPrefix("inventory:") {
                Text("BUILD").font(.system(size: 9, weight: .semibold)).tracking(0.7).foregroundStyle(.secondary)
                field("What it is (design)", $design)
                HStack {
                    Button(item.built ? "Save Design" : "Record build") { run { _ = try await model.engine("set_built", ["serial": item.serial, "design": design], as: Ignored.self); model.didWrite("\(item.serial) marked built") } }
                        .buttonStyle(.borderedProminent).disabled(working || (item.built && design == item.design))
                    if item.built {
                        Button("Clear Built…") { confirmClear = true }.disabled(working)
                    }
                }
                .confirmationDialog("Clear the build record for \(item.serial)?", isPresented: $confirmClear) {
                    Button("Clear", role: .destructive) { run { _ = try await model.engine("clear_built", ["serial": item.serial], as: Ignored.self); model.didWrite("Cleared \(item.serial)") } }
                } message: { Text("For a suppressor marked built by mistake.") }
                Text("Only approved Form 1s can be built.").font(.caption).foregroundStyle(.secondary)
                if item.manual == true && !item.built {
                    Divider()
                    Text("You marked this approved. eForms hasn't confirmed it.").font(.caption).foregroundStyle(.secondary)
                    Button("Undo Approved…") { confirmUndo = true }.disabled(working)
                        .confirmationDialog("Put \(item.serial) back to pending?", isPresented: $confirmUndo) {
                            Button("Undo Approved", role: .destructive) { run { _ = try await model.engine("unmark_approved", ["serial": item.serial], as: Ignored.self); model.didWrite("\(item.serial) is pending again") } }
                        } message: { Text("For an item marked approved by mistake.") }
                }
            } else if item.isWaiting {
                Label("Filed items are the record of what was submitted, so they can't be changed.", systemImage: "lock")
                    .font(.caption).foregroundStyle(.secondary)
                Divider()
                Text("ALREADY APPROVED?").font(.system(size: 9, weight: .semibold)).tracking(0.7).foregroundStyle(.secondary)
                Text("If Check approvals doesn't pick it up, record the approval yourself.").font(.caption).foregroundStyle(.secondary)
                field("Approval date (MM/DD/YYYY, optional)", $approvalDate)
                Button("Mark Approved…") { confirmApproved = true }.disabled(working)
                    .confirmationDialog("Mark \(item.serial) approved?", isPresented: $confirmApproved) {
                        Button("Mark Approved") { run { _ = try await model.engine("mark_approved", ["serial": item.serial, "date": approvalDate], as: Ignored.self); model.didWrite("\(item.serial) marked approved") } }
                    } message: { Text("Only do this if you have the approved Form 1 from ATF. This changes your records here, not anything in eForms.") }
            }
            if let error { Label(error, systemImage: "xmark.octagon.fill").foregroundStyle(.red).font(.callout) }
        }
        .disabled(model.running)
        .onAppear(perform: reset)
        .onChange(of: item) { _, _ in reset() }
    }

    private func reset() {
        serial = item.serial; caliber = item.caliber; length = item.length; design = item.design; approvalDate = ""; error = nil
    }

    private func field(_ label: String, _ text: Binding<String>, mono: Bool = false) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(label).font(.caption).foregroundStyle(.secondary)
            TextField(label, text: text).textFieldStyle(DeskTextFieldStyle()).labelsHidden()
                .font(mono ? .system(.body, design: .monospaced) : .body)
        }
    }

    private func run(_ work: @escaping () async throws -> Void) {
        working = true
        error = nil
        Task {
            do { try await work() } catch { self.error = error.localizedDescription }
            working = false
        }
    }
}

// MARK: - Filing progress

struct FilingPanel: View {
    let state: FilingState
    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            if state.yourTurn {
                HStack(alignment: .top, spacing: 14) {
                    Image(systemName: "hand.raised.fill").font(.system(size: 26)).foregroundStyle(.orange)
                    VStack(alignment: .leading, spacing: 6) {
                        Text("Your turn in the browser").font(.headline)
                        Text("1. Enter the 6-digit code from your email, click **Verify**")
                        Text("2. Enter your eForms PIN, click **Submit**")
                        Text("Waiting for the confirmation (up to 15 minutes)…").font(.caption).foregroundStyle(.secondary)
                    }
                    Spacer()
                }
                .padding(16).background(.orange.opacity(0.12), in: RoundedRectangle(cornerRadius: 12))
                .overlay(RoundedRectangle(cornerRadius: 12).stroke(.orange.opacity(0.5)))
            }
            ScrollViewReader { proxy in
                ScrollView {
                    VStack(alignment: .leading, spacing: 10) {
                        ForEach(state.groups) { group in
                            GroupCard(group: group, latest: group.id == state.groups.last?.id).id(group.id)
                        }
                    }
                }
                .onChange(of: state.groups.last?.id) { _, id in if let id { withAnimation { proxy.scrollTo(id, anchor: .bottom) } } }
            }
        }
        .padding(16)
    }

    struct GroupCard: View {
        let group: FilingState.Group
        let latest: Bool
        var body: some View {
            VStack(alignment: .leading, spacing: 10) {
                HStack {
                    if group.serial.isEmpty {
                        Text("Session").font(.headline)
                    } else {
                        Text(group.serial).font(.system(.headline, design: .monospaced))
                        if !group.caliber.isEmpty { Text("caliber \(group.caliber)").foregroundStyle(.secondary) }
                    }
                    Spacer()
                    if let number = group.number {
                        Label("Filed · application \(number)", systemImage: "checkmark.seal.fill")
                            .font(.callout.weight(.semibold)).foregroundStyle(.green)
                    } else if group.failed {
                        Label("Stopped", systemImage: "xmark.octagon.fill").font(.callout.weight(.semibold)).foregroundStyle(.red)
                    }
                }
                if !group.pages.isEmpty {
                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 170), spacing: 6)], alignment: .leading, spacing: 6) {
                        ForEach(group.pages) { page in
                            HStack(spacing: 6) {
                                switch page.state {
                                case .running: ProgressView().controlSize(.mini)
                                case .ok: Image(systemName: "checkmark.circle.fill").foregroundStyle(.green)
                                case .failed: Image(systemName: "xmark.circle.fill").foregroundStyle(.red)
                                case .stopped: Image(systemName: "minus.circle").foregroundStyle(.secondary)
                                }
                                Text(page.name).lineLimit(1).font(.callout)
                                Spacer(minLength: 0)
                            }
                            .padding(.horizontal, 8).padding(.vertical, 5)
                            .background(.quaternary.opacity(page.state == .running ? 0.6 : 0.3), in: RoundedRectangle(cornerRadius: 6))
                        }
                    }
                }
                if !group.reads.isEmpty && (latest || group.reads.contains { !$0.ok }) {
                    Grid(alignment: .leading, horizontalSpacing: 16, verticalSpacing: 4) {
                        GridRow {
                            Text("Field"); Text("Expected"); Text("Portal shows"); Text("")
                        }.font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                        ForEach(group.reads) { r in
                            GridRow {
                                Text(r.label)
                                Text(r.want).font(.system(.callout, design: .monospaced))
                                Text(r.got).font(.system(.callout, design: .monospaced))
                                Image(systemName: r.ok ? "checkmark" : "exclamationmark.triangle.fill").foregroundStyle(r.ok ? .green : .red)
                            }.font(.callout)
                        }
                    }
                    .padding(10).background(.background, in: RoundedRectangle(cornerRadius: 8))
                }
                ForEach(group.notes) { n in
                    Label(n.text, systemImage: n.warning ? "exclamationmark.triangle.fill" : "xmark.octagon.fill")
                        .foregroundStyle(n.warning ? .orange : .red).font(.callout).fixedSize(horizontal: false, vertical: true)
                }
            }
            .padding(14).frame(maxWidth: .infinity, alignment: .leading)
            .background(accent.opacity(0.04), in: RoundedRectangle(cornerRadius: 12))
            .overlay(RoundedRectangle(cornerRadius: 12).stroke(.quaternary))
        }
    }
}

// MARK: - Pipeline setup banner

struct NextSteps: View {
    @EnvironmentObject var model: AppModel
    var body: some View {
        if let overview = model.overview, !overview.configured || !overview.problems.isEmpty {
            HStack(spacing: 10) {
                Image(systemName: "exclamationmark.triangle").foregroundStyle(.orange)
                VStack(alignment: .leading, spacing: 3) {
                    Text(overview.configured ? "Settings need attention" : "Set up your details").font(.callout.weight(.medium))
                    Text(overview.configured ? overview.problems.prefix(2).joined(separator: " · ") : "Add your applicant details, responsible persons, CLEO and documents.")
                        .font(.caption).foregroundStyle(.secondary).lineLimit(2)
                }
                Spacer()
                Button(overview.configured ? "Check setup" : "Start setup") {
                    if overview.configured { model.showSetup = true } else { model.showSettings = true }
                }
            }.padding(12).background(.orange.opacity(0.07), in: RoundedRectangle(cornerRadius: 8)).disabled(model.running)
        }
    }
}
