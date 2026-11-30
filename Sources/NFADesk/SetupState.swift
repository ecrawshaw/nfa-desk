import CryptoKit
import Foundation

enum SetupStep: Int, Codable, CaseIterable, Identifiable {
    case helper = 1, install, disclaimer, whoFiles, you, otherPeople, documents, eligibility, cleo, options, check, practice
    var id: Int { rawValue }
    var title: String {
        switch self {
        case .helper: "Helper"
        case .install: "Install"
        case .disclaimer: "Before you begin"
        case .whoFiles: "Who files"
        case .you: "You"
        case .otherPeople: "Other people"
        case .documents: "Documents"
        case .eligibility: "Eligibility"
        case .cleo: "CLEO"
        case .options: "Options"
        case .check: "Check setup"
        case .practice: "Practice"
        }
    }
    var group: String {
        switch rawValue {
        case 1...3: "GET READY"
        case 4...5: "YOUR TRUST"
        case 6...8: "PEOPLE & DOCUMENTS"
        case 9...10: "FILING DETAILS"
        default: "CHECK & PRACTICE"
        }
    }
    static func steps(individual: Bool) -> [Self] { allCases.filter { !individual || $0 != .otherPeople } }
    func next(individual: Bool) -> Self? { Self.steps(individual: individual).first { $0.rawValue > rawValue } }
    func previous(individual: Bool) -> Self? { Self.steps(individual: individual).last { $0.rawValue < rawValue } }

    /// Engine messages deliberately use stable, impersonal field names.
    static func fixing(_ message: String) -> Self {
        let s = message.lowercased()
        if s.contains("python") || s.contains("chromium") || s.contains("browser") { return .install }
        if s.contains("helper folder") { return .helper }
        if s.contains("disclaimer") { return .disclaimer }
        if s.contains("5320") || s.contains("photo") || s.contains("fingerprint") || s.contains(".eft") || s.contains("supporting document") { return .documents }
        if s.contains("trust document") { return .documents }
        if s.contains("question") || s.contains("11.") || s.contains("eligibility") { return .eligibility }
        if s.contains("cleo") { return .cleo }
        if s.contains("responsible person") { return .otherPeople }
        if s.contains("you:") || s.contains("birth") || s.contains("residence") || s.contains("responsible_persons.0") || s.contains("race") || s.contains("sex") { return .you }
        if s.contains("trust name") || s.contains("trust.name") { return .whoFiles }
        if s.contains("backup") || s.contains("description") || s.contains("model") || s.contains("length") { return .options }
        return .check
    }
}

struct SetupDraft: Codable, Equatable {
    var step: SetupStep = .helper
    var done: Set<SetupStep> = []
    var settings: JSONValue?
    var newTemplate = ""
    var copies: [String: String] = [:]
    var accepted = false
    var cleoRead = false
    var finished = false
    var individual: Bool { settings?.value(at: "applicant_type")?.string == "individual" }
    var completedCount: Int { min(12, done.count + (individual && !done.contains(.otherPeople) ? 1 : 0)) }
    var resumeStep: SetupStep { individual && step == .otherPeople ? .documents : step }
    static func banner(draft: Self?, configured: Bool, problems: [SetupCheck]) -> String? {
        let count = problems.filter { $0.level != "ok" }.count
        if configured && count > 0 { return "Setup needs attention: \(count) items" }
        if let draft, !draft.finished { return "Finish setup (\(draft.completedCount) of 12)" }
        return configured ? nil : "Finish setup (0 of 12)"
    }
}

struct SetupDraftStore {
    var directory = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        .appendingPathComponent("NFA Desk/Setup", isDirectory: true)
    func url(workspace: URL?) -> URL {
        let key = workspace?.standardizedFileURL.path ?? "no-workspace"
        let hash = SHA256.hash(data: Data(key.utf8)).map { String(format: "%02x", $0) }.joined()
        return directory.appendingPathComponent(hash).appendingPathExtension("json")
    }
    func read(workspace: URL?) throws -> SetupDraft? {
        let path = url(workspace: workspace)
        guard FileManager.default.fileExists(atPath: path.path) else { return nil }
        return try JSONDecoder().decode(SetupDraft.self, from: Data(contentsOf: path))
    }
    func write(_ draft: SetupDraft, workspace: URL?) throws {
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true,
                                               attributes: [.posixPermissions: 0o700])
        let path = url(workspace: workspace)
        try JSONEncoder().encode(draft).write(to: path, options: .atomic)
        try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: path.path)
    }
}

enum InstallPhase: Int, CaseIterable {
    case starting, python, dependencies, browser, complete
    var title: String {
        switch self {
        case .starting: "Preparing the installer"
        case .python: "Private Python environment"
        case .dependencies: "Helper dependencies"
        case .browser: "Browser for eForms"
        case .complete: "Installation complete"
        }
    }
    static func parse(_ output: String, current: Self = .starting) -> Self {
        let s = output.lowercased()
        let found: Self
        if s.contains("installed. run ./atf") { found = .complete }
        else if s.contains("playwright install") || s.contains("chromium") || s.contains("chrome for testing") || s.contains("ffmpeg") { found = .browser }
        else if s.contains("pip install") || s.contains("requirements.txt") { found = .dependencies }
        else if s.contains("getting uv") || s.contains("getting python") || s.contains("using python") || s.contains(".venv") || s.contains("-m venv") { found = .python }
        else { found = current }
        return found.rawValue > current.rawValue ? found : current
    }
}
