import SwiftUI

struct FilingWizard: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let preselected: [String]
    /// Re-file (Advanced): the preselected rows are filed or disapproved; filing makes a NEW application.
    var force = false
    @State private var refileAck = false
    @State private var serials: [String] = []
    @State private var loadedPlanID: UUID?
    @State private var plan: FilePlan?
    @State private var working = true
    @State private var error: String?
    @State private var armed = false
    @State private var ssn = false

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            let count = plan?.items.count ?? serials.count
            Text("\(force ? "Re-file" : "File") \(count) Form \(count == 1 ? "1" : "1s")").font(.title2.bold())
            Text("Ready to file Form 1s. A final look before the browser opens.")
                .foregroundStyle(.secondary)
            Divider()
            if working {
                ProgressView("Loading filing plan…").frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                review
            }
            if model.running { Text("Finish the classic helper session first.").foregroundStyle(.red) }
            if let error { Text(error).foregroundStyle(.red) }
            HStack {
                Button("Cancel") { dismiss() }.disabled(working)
                Spacer()
                Button("Confirm and open the browser") { start() }
                    .buttonStyle(.borderedProminent).disabled(!canStart)
            }
        }
        .padding(24).frame(width: 830, height: 700)
        .interactiveDismissDisabled(working)
        .task {
            // Preselected serials may be newer than the snapshot (for example, newly added items).
            serials = preselected.isEmpty
                ? model.snapshot.items.filter { $0.status.isEmpty || $0.status == "queued" }.map(\.serial)
                : preselected
            await loadReview()
        }
        .task(id: loadedPlanID) {
            guard let id = loadedPlanID, !working, plan != nil else { return }
            do { try await Task.sleep(for: .seconds(1)) }
            catch { return }
            guard !Task.isCancelled, loadedPlanID == id, !working else { return }
            armed = true
        }
    }

    private var review: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                if let plan {
                    if plan.items.isEmpty { Text("Nothing to file").foregroundStyle(.secondary) }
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
                        TableColumn("") { item in
                            Button { remove(item.serial) } label: {
                                Image(systemName: "xmark").font(.caption)
                            }
                            .buttonStyle(.borderless)
                            .help("Remove from this filing")
                            .accessibilityLabel("Remove \(item.serial) from this filing")
                        }.width(32)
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

    private func invalidateReview() {
        armed = false
        loadedPlanID = nil
        plan = nil
        working = true
        error = nil
    }

    private func remove(_ serial: String) {
        serials = (plan?.items.map(\.serial) ?? serials).filter { $0 != serial }
        // Disarm synchronously, before scheduling the engine call.
        invalidateReview()
        Task { await loadReview() }
    }

    private func loadReview() async {
        invalidateReview()
        do {
            let value = try await model.engine("file_plan", ["serials": serials, "force": force], as: FilePlan.self)
            guard !Task.isCancelled else { return }
            plan = value
            serials = value.items.map(\.serial)
            working = false
            // A fresh identity also restarts the delay if a reload returns an identical plan.
            loadedPlanID = UUID()
        } catch {
            self.error = error.localizedDescription
            working = false
        }
    }

    private var canStart: Bool {
        FilingConfirmation.canConfirm(plan: plan, armed: armed, loading: working,
                                      running: model.running, hasWorkspace: model.workspace != nil,
                                      hasActiveRun: model.activeRun != nil, force: force, acknowledged: refileAck)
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

/// The same safety gate is checked by both the button and its action.
enum FilingConfirmation {
    static func canConfirm(plan: FilePlan?, armed: Bool, loading: Bool, running: Bool,
                           hasWorkspace: Bool, hasActiveRun: Bool, force: Bool, acknowledged: Bool) -> Bool {
        armed && !loading && !running && hasWorkspace && !hasActiveRun
            && plan?.problems.isEmpty == true && plan?.items.isEmpty == false
            && (!force || acknowledged)
    }
}
