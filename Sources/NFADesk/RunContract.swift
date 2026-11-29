import Foundation

/// A browser job (filing.py) that has the window: while `AppModel.activeRun` is set, RootView shows RunModeView.
enum RunKind: String {
    case file, practice, approvals, cleoPackets

    var title: String {
        switch self {
        case .file: return "Filing run"
        case .practice: return "Practice run"
        case .approvals: return "Check approvals"
        case .cleoPackets: return "CLEO packets"
        }
    }
    /// Only a real filing run can submit anything.
    var submits: Bool { self == .file }
}

@MainActor
final class ActiveRun: ObservableObject, Identifiable {
    let id = UUID()
    let kind: RunKind
    /// Serials this run works on, in order (empty for Check approvals).
    let serials: [String]
    let started = Date()
    let job = FilingJob()

    init(kind: RunKind, serials: [String]) {
        self.kind = kind
        self.serials = serials
    }
}

extension AppModel {
    /// Starts a filing.py job and hands the window to RunModeView. `payload` is the job's JSON (see filing.py):
    /// file: ["serials", "ssn", "force", "confirmed": true]; practice: ["job": "practice", "serial", "confirmed": true];
    /// approvals: ["job": "approvals", "confirmed": true]; cleoPackets: ["job": "cleo_packets", "serials", "fetch"].
    func beginRun(_ kind: RunKind, serials: [String], payload: [String: Any]) {
        guard activeRun == nil, let workspace else { return }
        let run = ActiveRun(kind: kind, serials: serials)
        activeRun = run
        run.job.start(workspace: workspace, job: payload)
    }

    /// Leaves run mode once the job has finished (Done button). Never call it while `job.running`.
    func endRun() {
        guard let run = activeRun, !run.job.running else { return }
        if run.kind == .approvals, let report = run.job.approvals {
            lastApprovals = report
            lastApprovalsAt = Date()
        }
        activeRun = nil
        didWrite("\(run.kind.title) finished; inventory refreshed")
    }
}
