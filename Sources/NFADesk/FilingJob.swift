import AppKit
import Combine
import Foundation

struct FilingResult: Decodable {
    struct Item: Decodable, Identifiable {
        let serial: String
        let status: String
        let application_number: String
        let submitted: Bool
        var id: String { serial }

        private enum CodingKeys: String, CodingKey { case serial, status, application_number, submitted }

        init(from decoder: Decoder) throws {
            let values = try decoder.container(keyedBy: CodingKeys.self)
            serial = try values.decode(String.self, forKey: .serial)
            status = try values.decode(String.self, forKey: .status)
            application_number = try values.decode(String.self, forKey: .application_number)
            submitted = try values.decodeIfPresent(Bool.self, forKey: .submitted) ?? false
        }
    }
    struct Packet: Decodable {
        let person: Int
        let path: String
        let missing: [String]
    }
    let items: [Item]
    let packets: [Packet]
    let cleo_later: Int
}

/// One complete line from filing.py. Unknown fields are deliberately tolerated.
struct FilingMessage: Decodable {
    let t: String
    let name: String?
    let serial: String?
    let people: Int?
    let id: Int?
    let kind: String?
    let text: String?
    let message: String?
    let caliber: String?
    let label: String?
    let want: String?
    let got: String?
    let ok: Bool?
    let number: String?
    let items: [FilingResult.Item]?
    let packets: [FilingResult.Packet]?
    let cleo_later: Int?

    var isBrowserFinish: Bool {
        kind == "continue" && (text ?? "").lowercased().contains("log out and close the browser")
    }

    static func parse(_ line: String) throws -> FilingMessage {
        try JSONDecoder().decode(Self.self, from: Data(line.utf8))
    }
}

/// Frames UTF-8 bytes before decoding, including split multibyte characters and a final unterminated line.
struct FilingLineParser {
    private var buffer = Data()
    mutating func feed(_ data: Data, finish: Bool = false) -> [String] {
        buffer.append(data)
        var lines: [String] = []
        while let end = buffer.firstIndex(of: 10) {
            lines.append(String(decoding: buffer[..<end], as: UTF8.self))
            buffer.removeSubrange(...end)
        }
        if finish && !buffer.isEmpty {
            lines.append(String(decoding: buffer, as: UTF8.self))
            buffer.removeAll()
        }
        return lines.filter { !$0.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
    }
}

@MainActor
final class FilingJob: ObservableObject {
    @Published private(set) var phase = ""
    @Published private(set) var stampedSerials: [String] = []
    @Published private(set) var events: [FilingMessage] = []
    @Published private(set) var question: FilingMessage?
    @Published private(set) var result: FilingResult?
    @Published private(set) var error: String?
    @Published private(set) var running = false
    @Published private(set) var details: [String] = []
    @Published private(set) var progress = FilingState()
    @Published private(set) var approvals: ApprovalsReport?
    struct Activity: Identifiable {
        let id: Int
        let date: Date
        let message: FilingMessage
    }
    @Published private(set) var activity: [Activity] = []
    @Published private(set) var stopRequested = false
    @Published private(set) var logURL: URL?
    @Published private(set) var logError: String?
    private let logDirectory: URL
    private var runLog: RunLog?

    init(logDirectory: URL = RunLog.directory) {
        self.logDirectory = logDirectory
    }

    private func reportLogError(_ error: Error) {
        logError = "The run log could not be saved: \(error.localizedDescription)"
    }

    /// A current-run done event is authoritative; a result must explicitly identify a new submission.
    func submittedNumber(for serial: String) -> String? {
        if let number = progress.groups.last(where: { $0.serial == serial })?.number, !number.isEmpty { return number }
        guard let item = result?.items.first(where: { $0.serial == serial }),
              item.submitted, !item.application_number.isEmpty else { return nil }
        return item.application_number
    }

    /// A timestamped protocol entry point, also useful for replaying a recorded run.
    func receive(_ line: String, at date: Date = Date()) throws {
        receive(try FilingMessage.parse(line), line: line, at: date)
    }
    /// Replays protocol data without launching a helper or connecting any input.
    func replay(_ lines: [String]) {
        guard process == nil else { return }
        for line in lines {
            do {
                let message = try FilingMessage.parse(line)
                switch message.t {
                case "phase", "stamped", "event", "question": running = true
                case "result", "approvals", "error": running = false
                default: break
                }
                receive(message, line: line)
            } catch {
                self.error = "Invalid filing response: \(error.localizedDescription)"
            }
        }
    }

    private var process: Process?
    private var input: FileHandle?

    func start(workspace: URL, serials: [String], ssn: Bool, force: Bool = false) {
        start(workspace: workspace, job: ["serials": serials, "ssn": ssn, "force": force, "confirmed": true])
    }

    /// Any filing.py job: {"job": "practice" | "approvals" | "cleo_packets", ...} (see filing.py's docstring).
    func start(workspace: URL, job: [String: Any]) {
        guard !running else { return }
        do {
            let log = try RunLog(directory: logDirectory, kind: job["job"] as? String ?? "file")
            runLog = log
            logURL = log.url
        } catch { reportLogError(error) }
        guard let script = Bundle.main.url(forResource: "filing", withExtension: "py") else {
            error = "The app's filing script is missing. Rebuild the Mac app."
            runLog = nil
            return
        }
        let process = Process()
        let stdin = Pipe(), stdout = Pipe(), stderr = Pipe()
        process.executableURL = workspace.appendingPathComponent(".venv/bin/python")
        process.arguments = [script.path, workspace.path]
        process.currentDirectoryURL = workspace
        var env = ProcessInfo.processInfo.environment
        env["PYTHONIOENCODING"] = "utf-8"
        env["PYTHONUNBUFFERED"] = "1"
        process.environment = env
        process.standardInput = stdin
        process.standardOutput = stdout
        process.standardError = stderr
        do {
            try process.run()
            self.process = process
            input = stdin.fileHandleForWriting
            running = true
            let log = runLog
            // Both pipes must drain concurrently, even when one has no output.
            let readers = DispatchGroup()
            readers.enter()
            DispatchQueue.global(qos: .utility).async {
                Self.read(stderr.fileHandleForReading) { line in
                    do { try log?.stderr(line) }
                    catch { DispatchQueue.main.async { self.reportLogError(error) } }
                    DispatchQueue.main.async { self.appendDetail(line) }
                }
                readers.leave()
            }
            DispatchQueue.global(qos: .userInitiated).async {
                Self.read(stdout.fileHandleForReading) { line in
                    let date = Date()
                    do { try log?.stdout(line, at: date) }
                    catch { DispatchQueue.main.async { self.reportLogError(error) } }
                    do {
                        let message = try FilingMessage.parse(line)
                        DispatchQueue.main.async { self.receive(message, line: line, at: date) }
                    } catch {
                        DispatchQueue.main.async { self.error = "Invalid filing response: \(error.localizedDescription)" }
                    }
                }
                process.waitUntilExit()
                readers.wait()
                DispatchQueue.main.async { self.finished(process.terminationStatus) }
            }
            try send(job)
        } catch {
            self.error = error.localizedDescription
            if running { process.interrupt() }
            else { runLog = nil }
        }
    }

    nonisolated private static func read(_ handle: FileHandle, line: (String) -> Void) {
        var parser = FilingLineParser()
        while true {
            let data = handle.availableData
            for value in parser.feed(data, finish: data.isEmpty) { line(value) }
            if data.isEmpty { break }
        }
        try? handle.close()
    }

    private func send(_ object: [String: Any]) throws {
        guard let input else { throw EngineError(message: "The filing job isn't connected.") }
        var data = try JSONSerialization.data(withJSONObject: object)
        data.append(10)
        try input.write(contentsOf: data)
    }

    func answer(_ id: Int, _ value: String) {
        guard process != nil else { return }
        guard running, question?.id == id else { return }
        do {
            try send(["id": id, "value": value])
            do { try runLog?.answer(id: id, kind: question?.kind, value: value) }
            catch { reportLogError(error) }
            question = nil
        } catch { self.error = error.localizedDescription }
    }

    func interrupt() {
        guard process != nil else { return }
        guard running else { return }
        stopRequested = true
        process?.interrupt()
    }

    private func appendDetail(_ line: String) {
        details.append(line)
        if details.count > 200 { details.removeFirst(details.count - 200) }
    }

    private func receive(_ message: FilingMessage, line: String, at date: Date = Date()) {
        activity.append(Activity(id: activity.count, date: date, message: message))
        switch message.t {
        case "phase": phase = message.name ?? ""
        case "stamped": if let serial = message.serial { stampedSerials.append(serial) }
        case "event":
            events.append(message)
            if let event = try? JSONDecoder().decode(BridgeEvent.self, from: Data(line.utf8)) { progress.apply(event) }
            if message.kind == "banner", process != nil {
                NSSound.beep()
                _ = NSApp.requestUserAttention(.informationalRequest)
            }
        case "question": question = message
        case "answered": if question?.id == message.id { question = nil }
        case "approvals": approvals = try? JSONDecoder().decode(ApprovalsReport.self, from: Data(line.utf8))
        case "result":
            result = FilingResult(items: message.items ?? [], packets: message.packets ?? [], cleo_later: message.cleo_later ?? 0)
        case "error": error = message.message ?? "Filing stopped."
        default: break
        }
    }

    /// Called after both output pipes have drained, including when replaying a run.
    func finished(_ status: Int32) {
        running = false
        question = nil
        try? input?.close()
        input = nil
        process = nil
        runLog = nil
        if result == nil && approvals == nil && error == nil {
            error = "The filing helper ended without a result (exit \(status)). Check the activity log and the eForms dashboard before trying again."
        }
        if status != 0 && error == nil {
            error = "The filing helper ended unexpectedly (exit \(status)). Review your saved progress and the eForms dashboard before trying again."
        }
        progress.finish(successfully: status == 0 && error == nil && !stopRequested)
    }
}


/// The Check approvals report from filing.py's approvals job.
struct ApprovalsReport: Decodable {
    struct Approved: Decodable, Identifiable, Hashable {
        let serial: String
        let caliber: String
        let overall_length: String
        let approved: String
        let notes: [String]
        var id: String { serial + approved }
    }
    struct Rejected: Decodable, Identifiable, Hashable {
        let serial: String
        let caliber: String
        let filed: String
        let status: String
        var id: String { serial }
    }
    let total: Int
    let suppressors: Int
    let other_nfa: String
    let unreadable: Int
    let matched: [Approved]
    let differs: [Approved]
    let unknown: [Approved]
    let disapproved: [Rejected]
    let marked_disapproved: [String]
    let correction: [String]
    let unsure: [String]
    let pending_submitted: [String]
    let recorded_filed: [String]
    let waiting: [String]
    let updated: Int
    let added: Int
    let new_nfa: Int
    let misread: Int
    let sent_to_server: Int
    let alerts: [String]
}
