import AppKit
import SwiftUI

/// One prompt from the helper (see Resources/gui_bridge.py for the protocol).
struct PromptChoice: Decodable, Hashable {
    let title: String
    let disabled: String?
    let checked: Bool
}

struct BridgePrompt: Identifiable, Equatable {
    enum Kind: String { case select, checkbox, confirm, text, path, autocomplete, input, pause }
    let id: Int
    let kind: Kind
    let message: String
    let error: String?
    let choices: [PromptChoice]
    let defaultIndex: Int?
    let defaultBool: Bool
    let defaultText: String
    let directories: Bool
    let secret: Bool
    /// auto_enter=False in ui.py: the questions that open the browser or re-file. No answer is pre-selected.
    let deliberate: Bool
    /// Clicks and keys only count once the prompt has been on screen a moment (ui.py drops typed-ahead keys too).
    let shown = Date()
    var armed: Bool { Date().timeIntervalSince(shown) > 1.0 }
}

struct BridgeEvent: Decodable {
    let t: String
    let ansi: String?
    let text: String?
    let id: Int?
    let kind: String?
    let message: String?
    let error: String?
    let choices: [PromptChoice]?
    let default_index: Int?
    let default_bool: Bool?
    let default_text: String?
    let dirs: Bool?
    let secret: Bool?
    let deliberate: Bool?
    // filing progress
    let name: String?
    let serial: String?
    let caliber: String?
    let label: String?
    let ok: Bool?
    let want: String?
    let got: String?
    let number: String?

    var prompt: BridgePrompt? {
        guard t == "ask", let id, let kind = kind.flatMap(BridgePrompt.Kind.init(rawValue:)) else { return nil }
        return BridgePrompt(id: id, kind: kind, message: message ?? "", error: error, choices: choices ?? [],
                            defaultIndex: default_index, defaultBool: default_bool ?? true, defaultText: default_text ?? "",
                            directories: dirs ?? false, secret: secret ?? false, deliberate: deliberate ?? false)
    }
}

/// The engine's filing events (atf.emit), as the native progress panel shows them.
struct FilingState: Equatable {
    enum PageState: Equatable { case running, ok, failed, stopped }
    struct Page: Identifiable, Equatable { let id: Int; let name: String; var state: PageState }
    struct Read: Identifiable, Equatable { let id: Int; let label: String; let want: String; let got: String; let ok: Bool }
    struct Note: Identifiable, Equatable { let id: Int; let warning: Bool; let text: String }
    struct Group: Identifiable, Equatable {
        let id: Int
        let serial: String
        let caliber: String
        var pages: [Page] = []
        var reads: [Read] = []
        var notes: [Note] = []
        var number: String?
        /// A done event can finish practice without an application number.
        var completed = false
        var step: RunStep = .signIn
        var isComplete: Bool { completed || number != nil }
        var hasFailure: Bool { failed || notes.contains { !$0.warning } || reads.contains { !$0.ok } }
        var failed: Bool { pages.contains { $0.state == .failed } }
    }
    var groups: [Group] = []
    var yourTurn = false
    /// Browser-only instructions are distinct from inline questions.
    var browserInstruction = ""
    private var next = 0

    enum RunStep: Int, CaseIterable {
        case prepare, signIn, fillAndVerify, upload, sign
        var title: String {
            switch self {
            case .prepare: return "Prepare"
            case .signIn: return "Sign in"
            case .fillAndVerify: return "Fill & verify"
            case .upload: return "Upload"
            case .sign: return "Sign"
            }
        }
    }

    /// Progress belongs to the item, not the last batch-cleanup section.
    func runStep(phase: String) -> RunStep {
        guard phase == "browser" || phase == "result" else { return .prepare }
        return groups.last?.step ?? .signIn
    }

    var currentGroupComplete: Bool { groups.last?.isComplete == true }

    func stepComplete(_ step: RunStep, phase: String) -> Bool {
        currentGroupComplete || step.rawValue < runStep(phase: phase).rawValue
    }

    func runSubtitle(phase: String) -> String {
        if let group = groups.last, group.isComplete {
            if let number = group.number, !number.isEmpty { return "Submitted · \(number)" }
            return "Complete"
        }
        switch phase {
        case "check": return "Checking the filing plan"
        case "stamp": return "Preparing and checking documents"
        case "browser", "result":
            let page = groups.last?.pages.last?.name ?? ""
            switch runStep(phase: phase) {
            case .prepare: return "Preparing the session"
            case .signIn: return "Documents prepared. Let's get you signed in."
            case .fillAndVerify: return "Filling: \(page)"
            case .upload:
                return page == "Read-back check" ? "Checking every field before signing" : "Uploading: \(page)"
            case .sign: return "Signing"
            }
        default: return "Preparing the session"
        }
    }

    private static func step(for page: String) -> RunStep {
        switch page.lowercased() {
        case "sign in", "sign-in", "log in", "login", "authentication": return .signIn
        case "applicant type", "intended use", "application", "applicant", "responsible person", "cleo",
             "firearm: manufacturer", "firearm: details": return .fillAndVerify
        case let name where name.hasPrefix("responsible person "): return .fillAndVerify
        case "firearm: supporting documents", "trust document", "attachments", "read-back check": return .upload
        case "certify": return .sign
        default:
            // Retain compatibility with older helper page names.
            let name = page.lowercased()
            if name == "sign" || ["sign &", "sign and", "signing", "submit"].contains(where: name.contains) { return .sign }
            if ["upload", "attachment", "electronic document", "supporting document"].contains(where: name.contains) { return .upload }
            return .fillAndVerify
        }
    }

    var lastFinishedGroup: Group? { groups.last { $0.completed || $0.number != nil } }

    /// A successful read-only job may finish without a done event or application number.
    mutating func finish(successfully: Bool) {
        closePage(successfully ? .ok : .stopped)
        yourTurn = false
        browserInstruction = ""
    }

    private mutating func id() -> Int { next += 1; return next }

    private mutating func current() -> Int {
        if groups.isEmpty { groups.append(Group(id: id(), serial: "", caliber: "")) }
        return groups.count - 1
    }

    private mutating func closePage(_ state: PageState) {
        guard !groups.isEmpty else { return }
        let g = groups.count - 1
        for i in groups[g].pages.indices where groups[g].pages[i].state == .running { groups[g].pages[i].state = state }
    }

    mutating func apply(_ e: BridgeEvent) {
        if ["row", "section", "done", "error"].contains(e.kind ?? "") { browserInstruction = "" }
        switch e.kind {
        case "row":
            closePage(.ok)
            // Later items in a batch reuse the signed-in browser: they start at filling, not sign-in.
            let signedIn = groups.contains { $0.step.rawValue > RunStep.signIn.rawValue }
            var group = Group(id: id(), serial: e.serial ?? "", caliber: e.caliber ?? "")
            if signedIn { group.step = .fillAndVerify }
            groups.append(group)
            yourTurn = false
        case "section":
            closePage(.ok)
            let g = current()
            let name = e.name ?? e.text ?? ""
            if !groups[g].isComplete {
                let nextStep = Self.step(for: name)
                if nextStep.rawValue > groups[g].step.rawValue { groups[g].step = nextStep }
            }
            groups[g].pages.append(Page(id: id(), name: name, state: .running))
            yourTurn = false
        case "expect":
            let g = current()
            groups[g].reads.append(Read(id: id(), label: e.label ?? "", want: e.want ?? "", got: e.got ?? "", ok: e.ok ?? false))
        case "banner":
            closePage(.ok)
            browserInstruction = e.text ?? ""
            if browserInstruction.lowercased().contains("signed & submitted") {
                groups[current()].step = .sign
            }
            yourTurn = !currentGroupComplete
        case "done":
            closePage(.ok)
            groups[current()].number = e.number
            groups[current()].completed = true
            groups[current()].step = .sign
            yourTurn = false
        case "error":
            closePage(.failed)
            let g = current()
            groups[g].notes.append(Note(id: id(), warning: false, text: e.text ?? ""))
            yourTurn = false
        case "warn":
            let g = current()
            groups[g].notes.append(Note(id: id(), warning: true, text: e.text ?? ""))
        default: break
        }
    }

    mutating func end() {
        closePage(.stopped)
        yourTurn = false
    }
}

struct LogLine: Identifiable, Equatable {
    let id: Int
    var text: AttributedString
}

/// Turns the helper's 16-colour ANSI output into styled lines. Keeps its state between chunks.
struct AnsiRenderer {
    private(set) var lines: [LogLine] = []
    private var current = AttributedString()
    private var pending = ""
    private var nextID = 0
    private var bold = false, dim = false, italic = false, underline = false
    private var color: Int?
    var fontSize: CGFloat = 12

    var allLines: [LogLine] {
        current.characters.isEmpty ? lines : lines + [LogLine(id: nextID, text: current)]
    }

    mutating func clear() {
        lines = []
        current = AttributedString()
        pending = ""
    }

    mutating func feed(_ chunk: String) {
        let text = pending + chunk
        pending = ""
        var run = ""
        var i = text.startIndex
        func flush() {
            if !run.isEmpty { current += styled(run); run = "" }
        }
        while i < text.endIndex {
            let c = text[i]
            if c == "\u{1b}" {
                let next = text.index(after: i)
                guard next < text.endIndex else { pending = String(text[i...]); break }
                if text[next] == "[" {
                    var j = text.index(after: next)
                    while j < text.endIndex, !(text[j].isLetter || text[j] == "~") { j = text.index(after: j) }
                    guard j < text.endIndex else { pending = String(text[i...]); break }
                    flush()
                    if text[j] == "m" { apply(String(text[text.index(after: next)..<j])) }
                    i = text.index(after: j)
                    continue
                } else if text[next] == "]" {  // OSC (links, titles): skip to BEL or ESC \
                    var j = text.index(after: next)
                    var done = false
                    while j < text.endIndex {
                        if text[j] == "\u{07}" { j = text.index(after: j); done = true; break }
                        if text[j] == "\u{1b}", text.index(after: j) < text.endIndex, text[text.index(after: j)] == "\\" {
                            j = text.index(j, offsetBy: 2); done = true; break
                        }
                        j = text.index(after: j)
                    }
                    guard done else { pending = String(text[i...]); break }
                    i = j
                    continue
                }
                i = text.index(after: next)
                continue
            }
            if c == "\n" || c == "\r\n" {
                flush()
                lines.append(LogLine(id: nextID, text: current))
                nextID += 1
                current = AttributedString()
            } else if c == "\r" {
                run = ""
                current = AttributedString()  // a progress line redrawing itself
            } else if c == "\u{07}" || c == "\u{08}" {
                // bell / backspace: nothing to draw
            } else {
                run.append(c)
            }
            i = text.index(after: i)
        }
        flush()
        if lines.count > 5000 { lines.removeFirst(lines.count - 5000) }
    }

    private mutating func apply(_ params: String) {
        var codes = params.split(separator: ";", omittingEmptySubsequences: false).map { Int($0) ?? 0 }
        if codes.isEmpty { codes = [0] }
        var k = 0
        while k < codes.count {
            let code = codes[k]
            switch code {
            case 0: bold = false; dim = false; italic = false; underline = false; color = nil
            case 1: bold = true
            case 2: dim = true
            case 3: italic = true
            case 4: underline = true
            case 22: bold = false; dim = false
            case 23: italic = false
            case 24: underline = false
            case 30...37, 90...97: color = code
            case 39: color = nil
            case 38, 48:  // extended colours: not sent at 16 colours; skip their parameters
                k += (k + 1 < codes.count && codes[k + 1] == 5) ? 2 : 4
            default: break
            }
            k += 1
        }
    }

    private func styled(_ s: String) -> AttributedString {
        var a = AttributedString(s)
        var font = Font.system(size: fontSize, design: .monospaced)
        if bold { font = font.bold() }
        if italic { font = font.italic() }
        a.font = font
        if underline { a.underlineStyle = .single }
        var fg: Color? = color.map(Self.color(for:))
        if dim { fg = (fg ?? .primary).opacity(0.55) }
        if let fg { a.foregroundColor = fg }
        return a
    }

    static func color(for code: Int) -> Color {
        switch code % 60 {  // 90-97 = bright versions of 30-37
        case 30: return Color(nsColor: .secondaryLabelColor)
        case 31: return Color(nsColor: .systemRed)
        case 32: return Color(nsColor: .systemGreen)
        case 33: return Color(nsColor: .systemOrange)
        case 34: return Color(nsColor: .systemBlue)
        case 35: return Color(nsColor: .systemPurple)
        case 36: return Color(nsColor: .systemTeal)
        default: return code >= 90 ? .primary : Color(nsColor: .secondaryLabelColor)
        }
    }
}

/// Runs a helper workflow through gui_bridge.py: output becomes native styled lines, prompts native controls.
@MainActor
final class GuiSession: ObservableObject {
    @Published private(set) var lines: [LogLine] = []
    @Published private(set) var status: String?
    @Published private(set) var prompt: BridgePrompt?
    @Published private(set) var running = false
    @Published private(set) var filing: FilingState?
    var onExit: ((Int32) -> Void)?

    private var renderer = AnsiRenderer()
    private var process: Process?
    private var input: FileHandle?
    /// Keeps App Nap off while the helper runs: the user is in the browser with this app behind it, and a napping app
    /// stops reading the helper's output (its progress stalls, and a full pipe would block the helper itself).
    private var activity: NSObjectProtocol?

    func start(python: URL, bridge: URL, workspace: URL, action: String, environment: [String: String]) throws {
        guard !running else { return }
        renderer.clear()
        lines = []
        status = nil
        prompt = nil
        filing = nil
        let process = Process()
        process.executableURL = python
        process.arguments = [bridge.path, workspace.path, action]
        process.currentDirectoryURL = workspace
        var env = environment
        env["PYTHONIOENCODING"] = "utf-8"
        env["PYTHONUNBUFFERED"] = "1"
        env["EFORMS_GUI_COLUMNS"] = env["EFORMS_GUI_COLUMNS"] ?? "120"
        env.removeValue(forKey: "TERM")
        process.environment = env
        let stdin = Pipe(), stdout = Pipe(), stderr = Pipe()
        process.standardInput = stdin
        process.standardOutput = stdout
        process.standardError = stderr

        let events = LineSplitter { [weak self] line in
            guard let event = try? JSONDecoder().decode(BridgeEvent.self, from: line) else { return }
            DispatchQueue.main.async { MainActor.assumeIsolated { self?.handle(event) } }  // FIFO keeps the order
        }
        stdout.fileHandleForReading.readabilityHandler = { handle in
            let data = handle.availableData
            if data.isEmpty { handle.readabilityHandler = nil } else { events.feed(data) }
        }
        stderr.fileHandleForReading.readabilityHandler = { [weak self] handle in
            let data = handle.availableData
            if data.isEmpty { handle.readabilityHandler = nil; return }
            let text = String(decoding: data, as: UTF8.self)
            DispatchQueue.main.async { MainActor.assumeIsolated { self?.append(text) } }
        }
        process.terminationHandler = { [weak self] proc in
            let code = proc.terminationStatus
            // Let the pipes drain what's left before reporting the end.
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.2) {
                MainActor.assumeIsolated { self?.ended(code) }
            }
        }
        try process.run()
        activity = ProcessInfo.processInfo.beginActivity(options: [.userInitiated, .idleSystemSleepDisabled],
                                                         reason: "A Form 1 helper session is running")
        self.process = process
        self.input = stdin.fileHandleForWriting
        running = true
    }

    func interrupt() {
        guard let process, process.isRunning else { return }
        process.interrupt()  // SIGINT = Ctrl-C: the helper logs out of eForms and stops
    }

    func answer(_ value: Any) {
        guard let prompt else { return }
        send(["id": prompt.id, "value": value])
    }

    func cancel() {
        guard let prompt else { return }
        send(["id": prompt.id, "cancel": true])
    }

    var transcript: String {
        String(renderer.allLines.map { String($0.text.characters) }.joined(separator: "\n"))
    }

    private func send(_ reply: [String: Any]) {
        guard let input, var data = try? JSONSerialization.data(withJSONObject: reply) else { return }
        data.append(0x0A)
        prompt = nil
        do { try input.write(contentsOf: data) } catch { append("\nCouldn't send the answer: \(error.localizedDescription)\n") }
    }

    private func handle(_ event: BridgeEvent) {
        switch event.t {
        case "out": append(event.ansi ?? "")
        case "status": status = event.text
        case "clear": renderer.clear(); lines = []; filing = nil
        case "filing":
            var state = filing ?? FilingState()
            state.apply(event)
            filing = state
        case "bell":
            NSSound.beep()
            NSApp.requestUserAttention(.criticalRequest)
        case "ask":
            guard let p = event.prompt else { return }
            prompt = p
            if !NSApp.isActive { NSApp.requestUserAttention(.informationalRequest) }
        default: break
        }
    }

    private func append(_ text: String) {
        renderer.feed(text)
        lines = renderer.allLines
    }

    private func ended(_ code: Int32) {
        guard running else { return }
        running = false
        prompt = nil
        status = nil
        filing?.end()
        if let activity { ProcessInfo.processInfo.endActivity(activity) }
        activity = nil
        input = nil
        process = nil
        append("\n\u{1b}[2mSession ended\(code == 0 ? "" : " (exit \(code))"). Choose a workflow above to continue.\u{1b}[0m\n")
        onExit?(code)
    }
}

/// Splits a byte stream into lines on a background queue.
final class LineSplitter: @unchecked Sendable {
    private var buffer = Data()
    private let lock = NSLock()
    private let onLine: (Data) -> Void
    init(_ onLine: @escaping (Data) -> Void) { self.onLine = onLine }
    func feed(_ data: Data) {
        lock.lock()
        buffer.append(data)
        var lines: [Data] = []
        while let newline = buffer.firstIndex(of: 0x0A) {
            lines.append(buffer[buffer.startIndex..<newline])
            buffer.removeSubrange(buffer.startIndex...newline)
        }
        lock.unlock()
        lines.forEach(onLine)
    }
}
