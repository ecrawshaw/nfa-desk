import Foundation

/// Calls Resources/engine.py: one Python run per call, JSON in and out. Writes use the helper's own functions.
struct EngineError: LocalizedError {
    let message: String
    var errorDescription: String? { message }
}

struct SetupCheck: Decodable, Identifiable, Hashable {
    let level: String
    let label: String
    let detail: String
    var id: String { label + detail }
}

struct EngineOverview: Decodable {
    let version: String
    let configured: Bool
    let problems: [String]
    let server: Bool
}

struct AddDefaults: Decodable {
    let serial: String
    let caliber: String
    let length: String
}

struct AddPreview: Decodable, Equatable {
    let serials: [String]
    let problems: [String]
}

enum Engine {
    static func call<T: Decodable>(_ method: String, _ params: [String: Any] = [:], workspace: URL,
                                   as type: T.Type) async throws -> T {
        guard let script = Bundle.main.url(forResource: "engine", withExtension: "py") else {
            throw EngineError(message: "The app's engine script is missing. Rebuild the Mac app.")
        }
        let python = workspace.appendingPathComponent(".venv/bin/python")
        let input = try JSONSerialization.data(withJSONObject: params)
        let data: Data = try await Task.detached {
            let process = Process()
            process.executableURL = python
            process.arguments = [script.path, workspace.path, method]
            process.currentDirectoryURL = workspace
            var env = ProcessInfo.processInfo.environment
            env["PYTHONIOENCODING"] = "utf-8"
            process.environment = env
            let stdin = Pipe(), stdout = Pipe()
            process.standardInput = stdin
            process.standardOutput = stdout
            process.standardError = FileHandle.nullDevice
            try process.run()
            try stdin.fileHandleForWriting.write(contentsOf: input)
            try stdin.fileHandleForWriting.close()
            let bytes = stdout.fileHandleForReading.readDataToEndOfFile()
            process.waitUntilExit()
            return bytes
        }.value
        guard let line = String(decoding: data, as: UTF8.self).split(separator: "\n").last,
              let object = try JSONSerialization.jsonObject(with: Data(line.utf8)) as? [String: Any] else {
            throw EngineError(message: "The helper didn't answer. Check setup, or run Install / repair dependencies.")
        }
        guard object["ok"] as? Bool == true else {
            throw EngineError(message: object["error"] as? String ?? "Something went wrong")
        }
        let result = try JSONSerialization.data(withJSONObject: object["result"] ?? NSNull(), options: [.fragmentsAllowed])
        return try JSONDecoder().decode(T.self, from: result)
    }
}

/// Any JSON result we only need to know succeeded.
struct Ignored: Decodable {
    init(from decoder: Decoder) throws {}
}

struct PresetCatalog: Decodable {
    let presets: [SubmissionPreset]
    let problems: [String]
}

struct SubmissionPreset: Decodable, Identifiable {
    struct Variant: Decodable, Identifiable {
        struct Caliber: Decodable { let value: String; let label: String }
        let id: String
        let label: String
        let model: String
        let overall_length: String
        let calibers: [Caliber]
    }
    let id: String
    let name: String
    let variants: [Variant]
}

struct PresetPreview: Decodable {
    struct Row: Decodable, Identifiable {
        let serial_number: String
        let caliber: String
        let overall_length: String
        let model: String
        var id: String { serial_number }
    }
    let rows: [Row]
    let problems: [String]
}

struct PresetAdded: Decodable { let added: [String] }

struct FilePlan: Decodable {
    struct Item: Decodable, Identifiable {
        let serial: String
        let caliber: String
        let overall_length: String
        let model: String
        let type: String
        var id: String { serial }
    }
    let items: [Item]
    let problems: [String]
    let individual: Bool
    let others: [String]
    let ssn_question: String
    let cleo_line: String
    let answers_line: String
}
