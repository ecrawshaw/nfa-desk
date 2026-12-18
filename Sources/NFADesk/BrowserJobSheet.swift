import AppKit
import SwiftUI

/// Native screens for the other browser jobs in filing.py: a practice run (fills one form, never submits),
/// Check approvals (read-only) and Make CLEO packets. Confirmation hands the window to run mode.
struct BrowserJobSheet: View {
    enum Mode: String, Identifiable {
        case practice, approvals, cleoPackets
        var id: String { rawValue }
        var title: String {
            switch self {
            case .practice: return "Practice run (nothing is submitted)"
            case .approvals: return "Check approvals"
            case .cleoPackets: return "Make CLEO packets"
            }
        }
    }

    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let mode: Mode
    @State private var practiceSerial = ""
    @State private var picked: Set<String> = []
    @State private var fetch = true
    @State private var armed = false
    @State private var startError: String?

    private var queued: [InventoryItem] { model.snapshot.items.filter { $0.status.isEmpty || $0.status == "queued" } }
    private var filed: [InventoryItem] { model.snapshot.items.filter { $0.status == "filed" || $0.status == "pending" } }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text(mode.title).font(.title2.bold())
            intro
            if model.running { Text("Finish the classic helper session first.").foregroundStyle(.red) }
            else if let startError { Text(startError).foregroundStyle(.red) }
            Spacer(minLength: 0)
            HStack {
                Button("Cancel") { dismiss() }
                Spacer()
                Button(startLabel) { start() }.buttonStyle(.borderedProminent).disabled(!canStart)
            }
        }
        .padding(24).frame(width: 830, height: 680)
        .task {
            practiceSerial = model.jobPreselect.first.flatMap { serial in
                queued.contains { $0.serial == serial } ? serial : nil
            } ?? queued.first?.serial ?? ""
            picked = model.jobPreselect.isEmpty ? Set(filed.map(\.serial))
                : Set(model.jobPreselect).intersection(filed.map(\.serial))
            try? await Task.sleep(for: .seconds(1))  // The browser opens only on a deliberate click.
            if !Task.isCancelled { armed = true }
        }
        .onDisappear { model.jobPreselect = [] }
    }

    private var startLabel: String {
        mode == .cleoPackets && !fetch ? "Make the packets" : "Open the browser"
    }

    private var canStart: Bool {
        guard armed, !model.running, model.workspace != nil, model.activeRun == nil else { return false }
        switch mode {
        case .practice: return !practiceSerial.isEmpty
        case .approvals: return true
        case .cleoPackets: return !picked.isEmpty
        }
    }

    @ViewBuilder private var intro: some View {
        switch mode {
        case .practice:
            Text("Fills this Form 1 in eForms the same way as filing, including the read-back check, then STOPS: it never ticks the certification or clicks Sign & Submit. The item stays queued; the draft stays in your eForms dashboard (delete it there, or it's deleted after 90 days). It clicks \"I affirm\" for you.")
                .padding(14).background(.green.opacity(0.1), in: RoundedRectangle(cornerRadius: 10))
            if queued.isEmpty {
                Text("Nothing queued: add a suppressor first (a test serial is fine; it is never submitted).").foregroundStyle(.secondary)
            } else {
                Picker("Practice with", selection: $practiceSerial) {
                    ForEach(queued) { Text("\($0.serial)  (caliber \($0.caliber))").tag($0.serial) }
                }.frame(maxWidth: 420)
            }
        case .approvals:
            Text("Reads your approved Form 1s on eForms. Read-only: it only clicks Search, View Form, View PDF and Go Home. Each PDF is saved to out/approved/, and suppressors are checked against your records by serial (caliber, overall length). SBRs, SBSs and other types go in their own list. The first run fetches every approved form (roughly 10-20 seconds each); later runs only fetch new approvals. It also looks at forms still in process (so ones you filed by hand can be recorded as filed) and for disapproved and returned ones. Before recording anything it didn't file itself, it asks.")
                .padding(14).background(.blue.opacity(0.08), in: RoundedRectangle(cornerRadius: 10))
        case .cleoPackets:
            Text("One PDF to mail per CLEO for these filed forms: a cover page, then each form's Form 1 CLEO copy and 5320.23 CLEO copy. The 5320.23 CLEO copies are re-stamped with each filed date. A Form 1 CLEO copy that isn't saved yet comes from eForms (read-only), while the form is still in process.")
                .padding(14).background(.blue.opacity(0.08), in: RoundedRectangle(cornerRadius: 10))
            if filed.isEmpty {
                Text("Nothing is filed and waiting at ATF.").foregroundStyle(.secondary)
            } else {
                List(filed) { item in
                    Toggle(isOn: Binding(get: { picked.contains(item.serial) }, set: { on in
                        if on { picked.insert(item.serial) } else { picked.remove(item.serial) }
                    })) {
                        HStack {
                            Text(item.serial).font(.system(.body, design: .monospaced)).frame(width: 150, alignment: .leading)
                            Text("caliber \(item.caliber)")
                            StatusBadge(status: item.status)
                        }
                    }.toggleStyle(.checkbox)
                }.frame(minHeight: 200)
                Toggle("Get missing Form 1 CLEO copies from eForms (opens the browser; read-only)", isOn: $fetch)
            }
        }
    }

    private func start() {
        guard canStart else { return }
        let started: Bool
        switch mode {
        case .practice:
            started = model.beginRun(.practice, serials: [practiceSerial],
                           payload: ["job": "practice", "serial": practiceSerial, "confirmed": true])
        case .approvals:
            started = model.beginRun(.approvals, serials: [], payload: ["job": "approvals", "confirmed": true])
        case .cleoPackets:
            let serials = filed.filter { picked.contains($0.serial) }.map(\.serial)
            started = model.beginRun(.cleoPackets, serials: serials,
                           payload: ["job": "cleo_packets", "serials": serials, "fetch": fetch])
        }
        if started { dismiss() }
        else { startError = "Finish the classic helper session first." }
    }
}

/// Live progress of a filing.py job: phase, per-item cards, the browser's questions, Stop.
struct JobRunView: View {
    @ObservedObject var job: FilingJob
    @Binding var stopAlert: Bool

    private var phaseText: String {
        switch job.phase {
        case "check": return "Checking"
        case "stamp": return "Making the 5320.23s"
        case "browser": return "In the browser"
        case "result": return "Saving the results"
        default: return job.phase.isEmpty ? "Starting" : job.phase
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                if job.running { ProgressView().controlSize(.small) }
                Text(job.running ? phaseText : "Finished").font(.headline)
                Spacer()
                if job.running { Button("Stop…", role: .destructive) { stopAlert = true } }
            }
            FilingPanel(state: job.progress)
            JobQuestionView(job: job)
            if let error = job.error { Text(error).foregroundStyle(.red).textSelection(.enabled) }
            DisclosureGroup("Details") {
                ScrollView {
                    Text(job.details.joined(separator: "\n")).font(.system(.caption, design: .monospaced))
                        .textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                }.frame(height: 90)
            }
        }
    }
}

/// Shared inline controls for filing.py's continue, yes/no and free-text questions.
struct JobQuestionView: View {
    @ObservedObject var job: FilingJob
    @State private var answer = ""

    var body: some View {
        Group {
            if let question = job.question, let id = question.id {
                VStack(alignment: .leading, spacing: 12) {
                    Text(question.isBrowserFinish ? "All done in eForms" : "ONE DETAIL TO CONFIRM").font(.caption2.weight(.semibold)).tracking(1.3)
                        .foregroundStyle(.secondary)
                    Text(question.text ?? "").fixedSize(horizontal: false, vertical: true)
                        .textSelection(.enabled)
                    switch question.kind {
                    case "continue": Button(question.isBrowserFinish ? "Log out and close the browser" : "Continue") { job.answer(id, "") }
                    case "yesno":
                        HStack {
                            Button("Yes") { job.answer(id, "y") }
                            Button("No") { job.answer(id, "n") }
                        }
                    default:
                        HStack {
                            TextField("Answer", text: $answer).textFieldStyle(DeskTextFieldStyle())
                            Button("Send") { job.answer(id, answer); answer = "" }
                        }
                    }
                }
                .padding(18).frame(maxWidth: .infinity, alignment: .leading)
                .background(.background, in: RoundedRectangle(cornerRadius: 10))
                .overlay(RoundedRectangle(cornerRadius: 10).stroke(Color(nsColor: .separatorColor).opacity(0.5)))
            }
        }
        .disabled(job.stopRequested || !job.running)
        .onChange(of: job.question?.id) { _, _ in answer = "" }
    }
}

struct PacketList: View {
    let packets: [FilingResult.Packet]
    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            ForEach(Array(packets.enumerated()), id: \.offset) { _, packet in
                HStack {
                    Image(systemName: "envelope").foregroundStyle(.secondary)
                    Text(packet.person == 1 ? "CLEO packet for your CLEO" : "CLEO packet for responsible person \(packet.person)'s CLEO (they mail it)")
                    Spacer()
                    Button("Open") { NSWorkspace.shared.open(URL(fileURLWithPath: packet.path)) }.disabled(packet.path.isEmpty)
                }
                ForEach(packet.missing, id: \.self) { Text("Not in the packet: \($0)").font(.caption).foregroundStyle(.orange) }
            }
        }
    }
}

struct ApprovalsReportView: View {
    let report: ApprovalsReport
    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Text("\(report.total) approved Form 1s: \(report.suppressors) suppressor(s)"
                     + (report.other_nfa.isEmpty ? "" : ", \(report.other_nfa)")
                     + (report.unreadable > 0 ? "; \(report.unreadable) with a type that couldn't be read (not recorded)" : ""))
                    .font(.headline)
                if !report.alerts.isEmpty {
                    VStack(alignment: .leading, spacing: 4) {
                        Text("Look at these").font(.subheadline.bold())
                        ForEach(report.alerts, id: \.self) { Text("• \($0)") }
                    }.padding(10).background(.red.opacity(0.08), in: RoundedRectangle(cornerRadius: 8))
                }
                approvedTable("Approved, check these", report.differs, .orange)
                approvedTable("Approved, NOT in your records", report.unknown, .blue)
                approvedTable("Approved, matches your records", report.matched, .green)
                if !report.disapproved.isEmpty {
                    Text("Disapproved or returned by ATF (\(report.disapproved.count))").font(.subheadline.bold()).foregroundStyle(.red)
                    ForEach(report.disapproved) { Text("\($0.serial) · caliber \($0.caliber) · filed \($0.filed) · eForms says \($0.status)") }
                    Text("\(report.marked_disapproved.count) marked disapproved. Find out why first (eForms has ATF's letter), fix it, then file them again (Advanced > Re-file).")
                        .font(.caption)
                }
                ForEach(report.correction, id: \.self) { Text("⚠ \($0): returned for correction: open it in eForms to see what ATF wants").foregroundStyle(.orange) }
                ForEach(report.unsure, id: \.self) { Text("⚠ \($0): not approved in eForms, but its dates don't show whether that's this filing").foregroundStyle(.orange) }
                ForEach(report.pending_submitted, id: \.self) { Text("⚠ \($0): pending here and in process on eForms, so it was submitted: Resolve pending > It was filed").foregroundStyle(.orange) }
                Text("Filed, not approved yet: \(report.waiting.count)" + (report.waiting.isEmpty ? "" : "  (\(report.waiting.prefix(12).joined(separator: ", "))\(report.waiting.count > 12 ? ", …" : ""))"))
                summary
            }.frame(maxWidth: .infinity, alignment: .leading).textSelection(.enabled)
        }.frame(maxHeight: 300)
    }

    private var summary: some View {
        VStack(alignment: .leading, spacing: 4) {
            if report.updated + report.added > 0 { Label("Inventory updated: \(report.updated) approval(s) recorded, \(report.added) suppressor(s) added.", systemImage: "checkmark.circle") }
            if !report.recorded_filed.isEmpty { Label("\(report.recorded_filed.count) item(s) in process on eForms recorded as filed.", systemImage: "checkmark.circle") }
            if report.new_nfa > 0 { Label("Other NFA items: \(report.new_nfa) added.", systemImage: "checkmark.circle") }
            if report.misread > 0 { Label("\(report.misread) suppressor(s) taken off the other NFA list.", systemImage: "checkmark.circle") }
            if report.sent_to_server > 0 { Label("\(report.sent_to_server) approval PDF(s) saved on your server.", systemImage: "checkmark.circle") }
            Text("PDFs: out/approved/").font(.caption).foregroundStyle(.secondary)
        }.foregroundStyle(.green)
    }

    @ViewBuilder private func approvedTable(_ title: String, _ items: [ApprovalsReport.Approved], _ color: Color) -> some View {
        if !items.isEmpty {
            VStack(alignment: .leading, spacing: 4) {
                Text("\(title) (\(items.count))").font(.subheadline.bold()).foregroundStyle(color)
                ForEach(items) { r in
                    HStack(alignment: .top) {
                        Text(r.serial).font(.system(.body, design: .monospaced)).frame(width: 120, alignment: .leading)
                        Text(r.caliber).frame(width: 70, alignment: .leading)
                        Text(r.overall_length.isEmpty ? "?" : "\(r.overall_length)\"").frame(width: 60, alignment: .leading)
                        Text(r.approved).frame(width: 95, alignment: .leading)
                        Text(r.notes.isEmpty ? "✔" : r.notes.joined(separator: "; ")).foregroundStyle(r.notes.isEmpty ? .green : .primary)
                    }.font(.callout)
                }
            }
        }
    }
}
