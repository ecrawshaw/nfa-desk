import AppKit
import SwiftUI

/// Observing the job separately keeps every protocol event visible in the full-window workspace.
struct RunModeView: View {
    @ObservedObject var run: ActiveRun
    var body: some View { RunWorkspace(run: run, job: run.job) }
}

private struct RunWorkspace: View {
    @EnvironmentObject private var model: AppModel
    let run: ActiveRun
    @ObservedObject var job: FilingJob
    @State private var stopAlert = false

    private var isFiling: Bool { run.kind == .file || run.kind == .practice }
    private var pages: [FilingState.Page] { job.progress.groups.flatMap(\.pages) }
    private var step: FilingState.RunStep { job.progress.runStep(phase: job.phase) }
    private var completedSerials: [String] {
        if run.kind == .practice, !job.running, job.result != nil, job.error == nil, !job.stopRequested { return run.serials }
        return run.serials.filter { serial in
            job.submittedNumber(for: serial) != nil || (run.kind == .practice && job.progress.groups.contains { $0.serial == serial && $0.completed })
        }
    }
    private var currentSerial: String? {
        if let group = job.progress.groups.last(where: { run.serials.contains($0.serial) }) { return group.serial }
        return run.serials.first { !completedSerials.contains($0) } ?? run.serials.last
    }
    private var currentItem: InventoryItem? { model.snapshot.items.first { $0.serial == currentSerial } }
    private var waitingForBrowser: Bool {
        job.running && !job.stopRequested && !job.progress.currentGroupComplete && job.phase == "browser" && (job.progress.yourTurn || step == .signIn)
    }
    private var progressValue: Double {
        if !job.running && job.error == nil && !job.stopRequested { return 1 }
        if isFiling, !run.serials.isEmpty {
            let partial = job.running && completedSerials.count < run.serials.count ? Double(step.rawValue) / 5 : 0
            return min(1, (Double(completedSerials.count) + partial) / Double(run.serials.count))
        }
        return Double(pages.filter { $0.state == .ok }.count) / Double(max(1, pages.count + (job.running ? 1 : 0)))
    }
    private var badge: String {
        switch run.kind {
        case .file: return "Live filing"
        case .practice: return "Practice: nothing is submitted"
        case .approvals, .cleoPackets: return "Read-only"
        }
    }
    private var badgeColor: Color { run.kind == .file ? .red : run.kind == .practice ? .green : .secondary }

    var body: some View {
        VStack(spacing: 0) {
            topBar
            Divider()
            HStack(alignment: .top, spacing: 0) {
                sessionColumn.frame(width: 218)
                Divider()
                VStack(alignment: .leading, spacing: 0) {
                    if !job.running {
                        outcomeHeader.padding(.horizontal, 30).padding(.top, 30).padding(.bottom, 18)
                        Divider()
                    }
                    ScrollView {
                        VStack(alignment: .leading, spacing: 24) {
                            if job.running { liveItem } else { outcome }
                        }.padding(30).frame(maxWidth: .infinity, alignment: .leading)
                    }
                }.frame(maxWidth: .infinity, maxHeight: .infinity)
                Divider()
                activityColumn.frame(width: 270)
            }.frame(maxWidth: .infinity, maxHeight: .infinity)
            Divider()
            footer
        }
        .background(Color(nsColor: .windowBackgroundColor))
        .interactiveDismissDisabled(job.running)
        .alert("Stop run?", isPresented: $stopAlert) {
            Button("Keep going", role: .cancel) {}
            Button("Stop run", role: .destructive) { job.interrupt() }
        } message: {
            Text("We'll log out and close the browser. Completed applications and your progress are kept. Wait for the run to finish before closing this window.")
        }
    }

    private var topBar: some View {
        HStack(spacing: 12) {
            Label(run.kind.title, systemImage: "play").font(.headline)
            Spacer()
            Text(badge).font(.caption.weight(.medium)).foregroundStyle(badgeColor)
                .padding(.horizontal, 10).padding(.vertical, 5).background(badgeColor.opacity(0.09), in: Capsule())
            if job.running {
                Button { stopAlert = true } label: { Label(job.stopRequested ? "Stopping…" : "Stop run", systemImage: "stop") }
                    .disabled(job.stopRequested)
            } else {
                Button("Done") { model.endRun() }
                    .buttonStyle(.borderedProminent).tint(.blue)
                    .keyboardShortcut(.defaultAction)
            }
        }.padding(.horizontal, 22).padding(.vertical, 14).background(.bar)
    }

    private var sessionColumn: some View {
        VStack(alignment: .leading, spacing: 18) {
            VStack(alignment: .leading, spacing: 8) {
                eyebrow(run.kind == .practice ? "PRACTICE SESSION" : "CURRENT SESSION")
                Text(isFiling ? "\(run.serials.count) Form 1 application\(run.serials.count == 1 ? "" : "s")"
                     : run.kind == .approvals ? "Approval check" : "CLEO packet session").font(.headline)
                Text("Started \(run.started.formatted(date: .abbreviated, time: .shortened))").font(.caption).foregroundStyle(.secondary)
                ProgressView(value: progressValue).accessibilityLabel("Overall progress").padding(.top, 6)
                Text(isFiling ? "\(completedSerials.count) of \(run.serials.count) complete"
                     : "\(pages.filter { $0.state == .ok }.count) sections complete").font(.caption2).foregroundStyle(.secondary)
            }.padding(.horizontal, 16).padding(.top, 24)
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 10) {
                    if isFiling {
                        ForEach(run.serials, id: \.self) { serial in serialRow(serial) }
                    } else {
                        if pages.isEmpty {
                            Label(job.running ? "Preparing the session" : "Session ended", systemImage: "doc.text")
                                .font(.callout).foregroundStyle(.secondary).padding(12)
                        }
                        ForEach(pages) { page in sectionRow(page) }
                    }
                }.padding(.horizontal, 12)
            }
        }.frame(maxHeight: .infinity, alignment: .top)
            .background(Color(nsColor: .controlBackgroundColor).opacity(0.5))
    }

    private func serialStatus(_ serial: String) -> (String, String, Color) {
        if let number = job.submittedNumber(for: serial) { return ("Submitted · \(number)", "checkmark.circle", .green) }
        if completedSerials.contains(serial) {
            return (run.kind == .practice ? "Practice complete" : "Complete · number not reported", "checkmark.circle", .green)
        }
        let group = job.progress.groups.last { $0.serial == serial }
        if group?.hasFailure == true { return ("Failed · needs attention", "exclamationmark.triangle", .red) }
        if !job.running {
            if serial == currentSerial && job.error != nil && !job.stopRequested {
                return ("Failed · needs attention", "exclamationmark.triangle", .red)
            }
            if let item = job.result?.items.first(where: { $0.serial == serial }),
               item.status == "filed", !item.application_number.isEmpty {
                return ("Already filed · \(item.application_number)", "clock.arrow.circlepath", .secondary)
            }
            return ("Stopped", "stop.circle", .secondary)
        }
        if serial == currentSerial {
            let text = job.progress.yourTurn || job.question != nil ? "Waiting for you" : group?.pages.last?.name ?? phaseTitle
            return (text, "clock", .accentColor)
        }
        return ("Up next", "doc.text", .secondary)
    }

    private func serialRow(_ serial: String) -> some View {
        let status = serialStatus(serial)
        return HStack(alignment: .top, spacing: 10) {
            Image(systemName: status.1).foregroundStyle(status.2).frame(width: 16)
            VStack(alignment: .leading, spacing: 6) {
                Text(serial).font(.system(.callout, design: .monospaced).weight(.semibold))
                Text(status.0).font(.caption).foregroundStyle(status.2).fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 0)
        }.padding(12).frame(maxWidth: .infinity, alignment: .leading)
            .background(serial == currentSerial && job.running ? Color.accentColor.opacity(0.07) : .clear, in: RoundedRectangle(cornerRadius: 8))
            .overlay(RoundedRectangle(cornerRadius: 8).stroke(serial == currentSerial && job.running ? Color.accentColor.opacity(0.25) : .clear))
    }

    private func sectionRow(_ page: FilingState.Page) -> some View {
        let waiting = page.state == .running && (job.progress.yourTurn || job.question != nil)
        return HStack(alignment: .top, spacing: 10) {
            Image(systemName: page.state == .ok ? "checkmark.circle" : page.state == .failed ? "xmark.circle" : "clock")
                .foregroundStyle(page.state == .ok ? Color.green : page.state == .failed ? .red : .secondary)
            VStack(alignment: .leading, spacing: 4) {
                Text(page.name).font(.callout.weight(.medium))
                Text(waiting ? "Waiting for you" : page.state == .ok ? "Complete" : page.state == .failed ? "Failed" : page.state == .stopped ? "Stopped" : "In progress")
                    .font(.caption).foregroundStyle(.secondary)
            }
            Spacer(minLength: 0)
        }.padding(12)
    }

    private var liveItem: some View {
        Group {
            if isFiling, let serial = currentSerial {
                VStack(alignment: .leading, spacing: 12) {
                    HStack(alignment: .top) {
                        eyebrow("ITEM \((run.serials.firstIndex(of: serial) ?? 0) + 1) OF \(run.serials.count)")
                        Spacer()
                        if let item = currentItem {
                            Text([item.model.isEmpty ? "Model not specified" : item.model, item.caliber].filter { !$0.isEmpty }.joined(separator: " · "))
                                .font(.caption).foregroundStyle(.secondary).padding(.horizontal, 8).padding(.vertical, 4)
                                .background(.quaternary, in: RoundedRectangle(cornerRadius: 4))
                        }
                    }
                    Text(serial).font(.system(size: 30, weight: .bold, design: .monospaced)).textSelection(.enabled)
                    Text(phaseTitle).foregroundStyle(.secondary)
                }
                stepper
            } else {
                VStack(alignment: .leading, spacing: 12) {
                    eyebrow("READ-ONLY SESSION")
                    Text(run.kind.title).font(.largeTitle.bold())
                    Text(pages.last?.name ?? phaseTitle).foregroundStyle(.secondary)
                }
            }
            if isFiling && job.progress.currentGroupComplete {
                VStack(alignment: .leading, spacing: 10) {
                    Label(job.progress.groups.last?.number == nil ? "Complete" : "Submitted", systemImage: "checkmark.circle.fill")
                        .font(.title2.bold()).foregroundStyle(.green)
                    Text(phaseTitle).foregroundStyle(.secondary)
                }.padding(22).frame(maxWidth: .infinity, alignment: .leading)
                    .background(Color.green.opacity(0.08), in: RoundedRectangle(cornerRadius: 10))
            }
            if waitingForBrowser { yourTurn }
            JobQuestionView(job: job)
            if job.stopRequested || (!job.progress.currentGroupComplete && !waitingForBrowser && job.question == nil) {
                HStack(spacing: 10) {
                    ProgressView().controlSize(.small)
                    Text(job.stopRequested ? "Logging out and saving progress…" : pages.last?.name ?? phaseTitle)
                        .font(.callout).foregroundStyle(.secondary)
                }
            }
            if let error = job.error { Label(error, systemImage: "exclamationmark.triangle").foregroundStyle(.red) }
            if let group = job.progress.groups.last {
                ForEach(group.notes) { note in
                    Label(note.text, systemImage: note.warning ? "exclamationmark.triangle" : "xmark.circle")
                        .font(.callout).foregroundStyle(note.warning ? Color.orange : .red)
                }
            }
        }
    }

    private var stepper: some View {
        HStack(alignment: .top, spacing: 0) {
            ForEach(FilingState.RunStep.allCases, id: \.rawValue) { item in
                let complete = job.progress.stepComplete(item, phase: job.phase)
                let active = item == step && !complete
                VStack(spacing: 8) {
                    Text(complete ? "✓" : "\(item.rawValue + 1)")
                        .font(.caption.weight(.semibold)).frame(width: 27, height: 27)
                        .foregroundStyle(active ? Color.white : complete ? .green : .secondary)
                        .background(active ? Color.accentColor : Color.secondary.opacity(0.1), in: Circle())
                    Text(item.title).font(.caption2).foregroundStyle(active ? Color.accentColor : .secondary)
                }.frame(maxWidth: .infinity).accessibilityElement(children: .combine)
                    .accessibilityLabel("\(item.title), \(complete ? "complete" : active ? "current step" : "up next")")
            }
        }.padding(.vertical, 8)
    }

    private var yourTurn: some View {
        VStack(alignment: .leading, spacing: 18) {
            Label("YOUR TURN", systemImage: "circle.fill").font(.caption2.weight(.semibold)).foregroundStyle(Color.accentColor)
            Text(browserHeading).font(.title2.bold())
            Label(step == .sign ? "1. Enter the 6-digit code from your email and click Verify.\n2. Enter your eForms PIN and click Submit."
                  : "Sign in to eForms and enter the emailed code there when asked. Your login stays in the browser.", systemImage: "macwindow")
                .font(.callout).foregroundStyle(.secondary).padding(14).frame(maxWidth: .infinity, alignment: .leading)
                .background(.background, in: RoundedRectangle(cornerRadius: 8))
            if step == .sign {
                Text("We're waiting for eForms' confirmation (up to 15 minutes). If eForms says the PIN is wrong, just enter it again there.")
                    .font(.callout).foregroundStyle(.secondary)
            }
            if let browser = browserApplication {
                Button { browser.activate(options: [.activateAllWindows]) } label: {
                    Label("Bring browser forward", systemImage: "arrow.up.forward.app")
                }.buttonStyle(.borderedProminent).controlSize(.large)
            }
            Label("Login, email codes, PIN and SSN stay in the browser.", systemImage: "lock").font(.caption2).foregroundStyle(.secondary)
        }.padding(22).frame(maxWidth: .infinity, alignment: .leading)
            .background(Color.accentColor.opacity(0.06), in: RoundedRectangle(cornerRadius: 10))
            .overlay(RoundedRectangle(cornerRadius: 10).stroke(Color.accentColor.opacity(0.3)))
    }

    private var browserHeading: String {
        let instruction = job.progress.browserInstruction.lowercased()
        if step == .sign { return "Verify your email code and sign in eForms." }
        if instruction.contains("code") && !instruction.contains("sign in") && !instruction.contains("log in") {
            return "Enter the emailed code in your browser."
        }
        return "Continue in your browser window."
    }

    private var browserApplication: NSRunningApplication? {
        NSWorkspace.shared.runningApplications.first {
            ["org.chromium.Chromium", "com.google.Chrome", "com.google.Chrome.canary", "com.google.Chrome.forTesting"].contains($0.bundleIdentifier ?? "")
                || ["Chromium", "Google Chrome", "Google Chrome for Testing"].contains($0.localizedName ?? "")
        }
    }
    private var phaseTitle: String { job.progress.runSubtitle(phase: job.phase) }

    private var needsAttention: Bool {
        job.error != nil || job.stopRequested || job.logError != nil
            || (isFiling && completedSerials.count < run.serials.count)
            || (run.kind == .file && job.result?.items.contains(where: { !$0.submitted }) == true)
    }

    private var diagnosticEvents: [FilingJob.Activity] {
        job.activity.filter { $0.message.t == "error" || ["error", "warn"].contains($0.message.kind ?? "") }
    }

    private var diagnostics: some View {
        VStack(alignment: .leading, spacing: 12) {
            Label("What went wrong", systemImage: "exclamationmark.triangle").font(.headline)
            if let error = job.error { Text(error).foregroundStyle(.red) }
            if let error = job.logError { Text(error).foregroundStyle(.red) }
            if job.stopRequested { Text("The run was stopped before it finished.") }
            if isFiling && completedSerials.count < run.serials.count {
                Text("\(run.serials.count - completedSerials.count) item(s) did not complete. Check the eForms dashboard before trying again.")
            }
            ForEach(diagnosticEvents) { entry in
                Text(activityText(entry.message)).foregroundStyle(entry.message.kind == "warn" ? Color.orange : .red)
            }
            if !job.details.isEmpty {
                Text("Last 20 stderr lines").font(.subheadline.bold())
                Text(job.details.suffix(20).joined(separator: "\n"))
                    .font(.system(.caption, design: .monospaced))
            }
            Button("Show run log in Finder") {
                if let url = job.logURL { NSWorkspace.shared.activateFileViewerSelecting([url]) }
            }.disabled(job.logURL == nil)
        }.textSelection(.enabled).padding(18).frame(maxWidth: .infinity, alignment: .leading)
            .background(Color.orange.opacity(0.08), in: RoundedRectangle(cornerRadius: 10))
            .overlay(RoundedRectangle(cornerRadius: 10).stroke(Color.orange.opacity(0.3)))
    }

    private var outcomeHeader: some View {
        VStack(alignment: .leading, spacing: 18) {
            eyebrow("SESSION ENDED")
            Label(job.stopRequested ? "Run stopped" : needsAttention ? "Run needs attention"
                  : run.kind == .file ? "Submitted · \(completedSerials.count) of \(run.serials.count)" : "Run complete",
                  systemImage: needsAttention ? "exclamationmark.triangle" : "checkmark.circle").font(.title.bold())
        }.fixedSize(horizontal: false, vertical: true).textSelection(.enabled)
    }

    private var outcome: some View {
        VStack(alignment: .leading, spacing: 18) {
            if run.kind == .practice { Text("Nothing was submitted. Your item stays queued; any draft remains in your eForms dashboard.").foregroundStyle(.secondary) }
            if let error = job.error { Text(error).foregroundStyle(.red).textSelection(.enabled) }
            if let result = job.result {
                ForEach(result.items) { item in
                    VStack(alignment: .leading, spacing: 6) {
                        Text(item.serial).font(.system(.headline, design: .monospaced))
                        if let number = job.submittedNumber(for: item.serial) {
                            Label("Submitted · \(number)", systemImage: "checkmark.circle").foregroundStyle(.green)
                        } else {
                            if job.progress.groups.last(where: { $0.serial == item.serial })?.hasFailure == true {
                                Label("Failed · needs attention", systemImage: "exclamationmark.triangle").foregroundStyle(.red)
                            }
                            if item.status == "filed" && !item.application_number.isEmpty {
                                Text("Already filed · \(item.application_number)").foregroundStyle(.secondary)
                            } else {
                                Text(item.status == "pending" ? "Needs attention · check the eForms dashboard before trying again"
                                 : item.status.isEmpty || item.status == "queued" ? "Not submitted · queued" : item.status.capitalized).foregroundStyle(.secondary)
                            }
                        }
                    }.padding(14).frame(maxWidth: .infinity, alignment: .leading).background(.background, in: RoundedRectangle(cornerRadius: 8))
                }
                if !result.packets.isEmpty { PacketList(packets: result.packets) }
                if result.cleo_later > 0 { Text("\(result.cleo_later) CLEO copies still need packets. Make them from CLEO packets.").foregroundStyle(.orange) }
                if run.kind == .cleoPackets && result.packets.isEmpty { Text("No CLEO packets were produced.").foregroundStyle(.secondary) }
            }
            if let report = job.approvals { ApprovalsReportView(report: report) }
            ForEach(job.progress.groups) { group in
                ForEach(group.notes) { note in
                    Label(note.text, systemImage: note.warning ? "exclamationmark.triangle" : "xmark.circle").font(.callout).foregroundStyle(note.warning ? Color.orange : .red)
                }
            }
            ForEach(job.progress.groups) { group in
                ForEach(group.reads.filter { !$0.ok }) { read in
                    Text("\(group.serial) · \(read.label): expected \(read.want); read back \(read.got)")
                        .font(.callout).foregroundStyle(.red)
                }
            }
            if needsAttention { diagnostics }
        }.textSelection(.enabled)
    }

    private var activityColumn: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Activity & checks").font(.headline)
            Text("Read back. Compare. Confirm.").font(.caption).foregroundStyle(.secondary)
            ScrollViewReader { proxy in
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 16) {
                        if job.activity.isEmpty { Text("Starting the helper…").font(.caption).foregroundStyle(.secondary) }
                        ForEach(job.activity) { entry in activityEntry(entry).id(entry.id) }
                    }.padding(.vertical, 12)
                }
                .onChange(of: job.activity.count) { _, _ in
                    if let id = job.activity.last?.id { proxy.scrollTo(id, anchor: .bottom) }
                }
            }.frame(maxHeight: .infinity)
            if let previous = job.progress.lastFinishedGroup
                ?? job.progress.groups.last(where: { completedSerials.contains($0.serial) }), !previous.reads.isEmpty {
                readBack(previous)
            }
        }.padding(18).frame(maxHeight: .infinity, alignment: .top).background(.quaternary.opacity(0.2))
    }

    private func activityEntry(_ entry: FilingJob.Activity) -> some View {
        let event = entry.message
        return HStack(alignment: .top, spacing: 10) {
            Circle().fill(event.ok == false || event.kind == "error" || event.t == "error" ? Color.red : event.kind == "warn" ? .orange : .secondary.opacity(0.5))
                .frame(width: 5, height: 5).padding(.top, 5)
            VStack(alignment: .leading, spacing: 5) {
                Text(entry.date, format: .dateTime.hour().minute().second()).font(.system(size: 9)).foregroundStyle(.tertiary)
                Text(activityText(event)).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true).textSelection(.enabled)
            }
        }
    }
    private func activityText(_ message: FilingMessage) -> String {
        switch message.t {
        case "phase":
            switch message.name {
            case "check": return "Checking the plan"
            case "stamp": return "Preparing documents"
            case "browser": return "Opening eForms"
            case "result": return "Saving results"
            default: return message.name ?? "Working"
            }
        case "stamped": return "5320.23 PDFs prepared · \(message.serial ?? "")"
        case "question": return "Waiting for your answer"
        case "result": return "Results saved"
        case "approvals": return "Approval report received"
        case "error": return message.message ?? "Run stopped"
        default:
            if message.kind == "expect" { return "\(message.label ?? "Field") · \(message.ok == true ? "matched" : "mismatch")" }
            if message.kind == "row" { return "Started \(message.serial ?? "item")" }
            if message.kind == "done", let number = message.number { return "Submitted · \(number)" }
            return message.text ?? message.name ?? message.kind ?? "Working"
        }
    }

    private func readBack(_ group: FilingState.Group) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            Label(group.reads.allSatisfy(\.ok) ? "Previous item · verified" : "Previous item · check mismatches",
                  systemImage: group.reads.allSatisfy(\.ok) ? "checkmark.circle" : "exclamationmark.triangle")
                .font(.caption).foregroundStyle(group.reads.allSatisfy(\.ok) ? Color.green : .orange)
            Text(group.serial).font(.system(.caption, design: .monospaced)).foregroundStyle(.secondary)
            ScrollView {
                VStack(alignment: .leading, spacing: 10) {
                    ForEach(group.reads) { read in
                        // A match is one compact row (label, value, check); a mismatch shows both values.
                        VStack(alignment: .leading, spacing: 3) {
                            HStack(spacing: 6) {
                                Text(read.label).foregroundStyle(.secondary)
                                Spacer()
                                if read.ok { Text(read.got).foregroundStyle(.primary).lineLimit(1).truncationMode(.middle) }
                                Image(systemName: read.ok ? "checkmark" : "xmark").foregroundStyle(read.ok ? Color.green : .red)
                            }
                            if !read.ok {
                                Text("Expected: \(read.want)")
                                Text("Read back: \(read.got)")
                            }
                        }.font(.caption2)
                    }
                }
            }.frame(maxHeight: 220)
            Divider()
            Text("\(group.reads.filter(\.ok).count) / \(group.reads.count) fields matched").font(.caption2).foregroundStyle(.secondary)
        }.padding(12).background(.background, in: RoundedRectangle(cornerRadius: 8))
            .overlay(RoundedRectangle(cornerRadius: 8).stroke(Color(nsColor: .separatorColor).opacity(0.5)))
    }

    private var footer: some View {
        HStack(alignment: .top, spacing: 24) {
            Label("Safe to stop at any time. We'll log out and keep your progress.", systemImage: "checkmark.shield")
            Spacer(minLength: 0)
            Label("This log contains no passwords, email codes, SSNs or signing PINs.", systemImage: "lock")
            if !job.running {
                Button("Done") { model.endRun() }
                    .buttonStyle(.bordered).controlSize(.small)
                    .keyboardShortcut(.cancelAction)
            }
        }.font(.caption2).foregroundStyle(.secondary).padding(.horizontal, 20).padding(.vertical, 12)
    }
    private func eyebrow(_ text: String) -> some View {
        Text(text).font(.system(size: 9, weight: .semibold)).tracking(1.5).foregroundStyle(.secondary)
    }
}
