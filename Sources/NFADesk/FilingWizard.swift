import SwiftUI

struct FilingWizard: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let preselected: [String]
    /// Re-file (Advanced): the preselected rows are filed or disapproved; filing makes a NEW application.
    var force = false
    @State private var refileAck = false
    @State private var step = 0
    @State private var selected: Set<String> = []
    @State private var pickItems: [FilePlan.Item] = []
    @State private var plan: FilePlan?
    @State private var working = true
    @State private var error: String?
    @State private var armed = false
    @State private var ssn = false

    private var queued: [InventoryItem] {
        force ? model.snapshot.items.filter { preselected.contains($0.serial) }
              : model.snapshot.items.filter { $0.status.isEmpty || $0.status == "queued" }
    }
    private var serials: [String] { pickItems.filter { selected.contains($0.serial) }.map(\.serial) }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("Filing plan").font(.title2.bold())
            Text(step == 0 ? "Choose the Form 1 applications for this run." : "Ready to file Form 1s. A final look before the browser opens.")
                .foregroundStyle(.secondary)
            Divider()
            if step == 0 { pick } else { review }
            if model.running { Text("Finish the classic helper session first.").foregroundStyle(.red) }
            else if let error { Text(error).foregroundStyle(.red) }
            HStack {
                Button("Cancel") { dismiss() }.disabled(working)
                Spacer()
                if step == 0 {
                    Button(working ? "Checking…" : "Review") { Task { await loadReview() } }
                        .buttonStyle(.borderedProminent).disabled(selected.isEmpty || working)
                } else {
                    Button("Back") { step = 0; armed = false }
                    Button("Start filing run") { start() }
                        .buttonStyle(.borderedProminent).disabled(!canStart)
                }
            }
        }
        .padding(24).frame(width: 830, height: 700)
        .interactiveDismissDisabled(working)
        .task {
            // Read newly added serials from the engine even if snapshot refresh is still in flight.
            let requested = preselected.isEmpty ? queued.map(\.serial) : preselected
            pickItems = queued.map { FilePlan.Item(serial: $0.serial, caliber: $0.caliber,
                                                  overall_length: $0.length, model: "…", type: $0.kind) }
            selected = Set(requested)
            do {
                let value = try await model.engine("file_plan", ["serials": requested, "force": force], as: FilePlan.self)
                pickItems = value.items
                selected = Set(value.items.map(\.serial))
            } catch { self.error = error.localizedDescription }
            working = false
        }
        .task(id: step) {
            guard step == 1, plan != nil else { return }
            armed = false
            try? await Task.sleep(for: .seconds(1))
            if !Task.isCancelled, step == 1 { armed = true }
        }
    }

    private var pick: some View {
        VStack(alignment: .leading) {
            Text("Choose queued items").font(.headline)
            List(pickItems) { item in
                Toggle(isOn: Binding(get: { selected.contains(item.serial) }, set: { on in
                    if on { selected.insert(item.serial) } else { selected.remove(item.serial) }
                })) {
                    HStack {
                        Text(item.serial).font(.system(.body, design: .monospaced)).frame(width: 150, alignment: .leading)
                        Text(item.caliber).frame(width: 90, alignment: .leading)
                        Text("\(item.overall_length) in").frame(width: 90, alignment: .leading)
                        Text(item.model)
                    }
                }.toggleStyle(.checkbox)
            }
            .disabled(working)
            if pickItems.isEmpty && !working { Text("Nothing queued. Add items first.").foregroundStyle(.secondary) }
        }
    }

    private var review: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                if let plan {
                    ForEach(plan.problems, id: \.self) { Text($0).foregroundStyle(.red) }
                    Label("Enter your login, emailed code, SSN (if selected below) and signing PIN directly in eForms.",
                          systemImage: "lock.shield")
                        .font(.callout).padding(12)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(.blue.opacity(0.08), in: RoundedRectangle(cornerRadius: 8))
                    Text("\(plan.items.count) ITEMS IN THIS RUN").font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                    Table(plan.items) {
                        TableColumn("Serial number", value: \.serial)
                        TableColumn("Model", value: \.model)
                        TableColumn("Caliber", value: \.caliber)
                        TableColumn("OAL") { Text("\($0.overall_length) in") }
                    }
                    .frame(height: min(220, CGFloat(plan.items.count * 30 + 36)))
                    Text("FILING DETAILS").font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                    HStack(alignment: .top, spacing: 14) {
                        GroupBox {
                            VStack(alignment: .leading, spacing: 8) {
                                Label("Filing as: \(plan.individual ? "Individual" : "Trust")", systemImage: "person.2")
                                    .font(.headline)
                                if !plan.others.isEmpty {
                                    Text("Other responsible persons: \(plan.others.joined(separator: ", "))")
                                }
                                if !plan.answers_line.isEmpty { Text(plan.answers_line) }
                            }.frame(maxWidth: .infinity, alignment: .leading).padding(8)
                        }
                        GroupBox {
                            VStack(alignment: .leading, spacing: 8) {
                                Text("CLEO notification").font(.headline)
                                Text(plan.cleo_line).foregroundStyle(.secondary)
                            }.frame(maxWidth: .infinity, alignment: .leading).padding(8)
                        }
                    }
                    if force {
                        VStack(alignment: .leading, spacing: 8) {
                            Text("Filing again makes a NEW application for the same serial.").font(.headline)
                            Text("For a disapproved one, fix what it was disapproved for first (eForms has ATF's letter), e.g. a new 5320.23 template if an address was wrong. For one that is already filed, this creates a SECOND application. The form uses your settings as they are now.")
                            Toggle("I understand: file it again", isOn: $refileAck)
                        }.padding(14).background(.red.opacity(0.08), in: RoundedRectangle(cornerRadius: 10))
                    }
                    Toggle("Enter \(plan.ssn_question) in the browser on each form (optional; leaving it blank may delay processing)", isOn: $ssn)
                        .toggleStyle(.checkbox)
                    Text("By confirming, you affirm that each is a legitimate Form 1 application (the portal's \"I affirm\"), and you authorize the app to tick the certification and click Sign & Submit for each one, only after every read-back check and the portal's validation pass. You still enter the code and PIN.")
                        .padding(16).background(.orange.opacity(0.1), in: RoundedRectangle(cornerRadius: 10))
                }
            }.textSelection(.enabled)
        }
    }

    private func loadReview() async {
        working = true
        error = nil
        do {
            plan = try await model.engine("file_plan", ["serials": serials, "force": force], as: FilePlan.self)
            armed = false
            step = 1
        } catch { self.error = error.localizedDescription }
        working = false
    }

    private var canStart: Bool {
        armed && !working && !model.running && model.workspace != nil && model.activeRun == nil
            && plan?.problems.isEmpty == true && plan?.items.isEmpty == false
            && (!force || refileAck)
    }

    private func start() {
        guard canStart else { return }
        if model.beginRun(.file, serials: serials,
                          payload: ["serials": serials, "ssn": ssn, "force": force, "confirmed": true]) {
            dismiss()
        } else {
            error = "Finish the classic helper session first."
        }
    }
}
