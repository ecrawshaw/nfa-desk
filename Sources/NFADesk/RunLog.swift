import AppKit
import Foundation

/// Only live helper output and fixed button answers enter this writer. Each record is synced
/// before returning, independently of the UI's lifetime and the other output pipe.
final class RunLog: @unchecked Sendable {
    static var directory: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/NFA Desk/Runs", isDirectory: true)
    }

    let url: URL
    private let handle: FileHandle
    private let lock = NSLock()

    init(directory: URL = RunLog.directory, kind: String, at date: Date = Date()) throws {
        let fm = FileManager.default
        try fm.createDirectory(at: directory, withIntermediateDirectories: true)
        let directory = directory.resolvingSymlinksInPath()
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.dateFormat = "yyyy-MM-dd HHmmss"
        let safeKind = kind.filter { $0.isLetter || $0.isNumber || $0 == "_" }
        let stem = "\(formatter.string(from: date)) \(safeKind)"
        var candidate = directory.appendingPathComponent(stem + ".jsonl")
        if try fm.contentsOfDirectory(atPath: directory.path).contains(where: { $0.hasPrefix(stem) && $0.hasSuffix(".jsonl") }) {
            candidate = directory.appendingPathComponent("\(stem) (\(UUID().uuidString)).jsonl")
        }
        url = candidate
        guard fm.createFile(atPath: url.path, contents: nil, attributes: [.posixPermissions: 0o600]) else {
            throw CocoaError(.fileWriteUnknown)
        }
        handle = try FileHandle(forWritingTo: url)
        // Preserve this run even when multiple runs begin in the same second.
        let older = try Self.files(in: directory).filter { $0.lastPathComponent != url.lastPathComponent }
        for file in older.dropFirst(49) { try fm.removeItem(at: file) }
    }

    deinit { try? handle.close() }

    func stdout(_ line: String, at date: Date = Date()) throws {
        // Embed the original JSON verbatim, including unknown fields. Keep malformed output too.
        let raw = (try? JSONSerialization.jsonObject(with: Data(line.utf8), options: [.fragmentsAllowed])) != nil
        let payload = raw ? "\"raw\":\(line)" : "\"t\":\"stdout\",\"text\":\(try Self.json(line))"
        try append(payload, at: date)
    }

    func stderr(_ line: String, at date: Date = Date()) throws {
        try append("\"t\":\"stderr\",\"text\":\(try Self.json(line))", at: date)
    }

    func answer(id: Int, kind: String?, value: String) throws {
        guard (kind == "continue" && value.isEmpty) || (kind == "yesno" && ["y", "n"].contains(value)) else { return }
        try append("\"t\":\"answer\",\"id\":\(id),\"value\":\(try Self.json(value))", at: Date())
    }

    private static func json(_ value: String) throws -> String {
        String(decoding: try JSONEncoder().encode(value), as: UTF8.self)
    }

    private func append(_ payload: String, at date: Date) throws {
        lock.lock()
        defer { lock.unlock() }
        let timestamp = ISO8601DateFormatter().string(from: date)
        try handle.write(contentsOf: Data("{\"timestamp\":\"\(timestamp)\",\(payload)}\n".utf8))
        try handle.synchronize()
    }

    static func files(in directory: URL = RunLog.directory) throws -> [URL] {
        let keys: Set<URLResourceKey> = [.creationDateKey, .isRegularFileKey]
        return try FileManager.default.contentsOfDirectory(at: directory.resolvingSymlinksInPath(), includingPropertiesForKeys: Array(keys))
            .filter { $0.pathExtension == "jsonl" && (try? $0.resourceValues(forKeys: keys).isRegularFile) == true }
            .sorted {
                let lhs = (try? $0.resourceValues(forKeys: keys).creationDate) ?? .distantPast
                let rhs = (try? $1.resourceValues(forKeys: keys).creationDate) ?? .distantPast
                return lhs == rhs ? $0.lastPathComponent > $1.lastPathComponent : lhs > rhs
            }
    }

    static func showFolder() {
        do {
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            NSWorkspace.shared.open(directory)
        } catch { NSAlert(error: error).runModal() }
    }

    static func openLast() {
        do {
            if let file = try files().first { NSWorkspace.shared.open(file) }
            else { showFolder() }
        } catch {
            if !FileManager.default.fileExists(atPath: directory.path) { showFolder() }
            else { NSAlert(error: error).runModal() }
        }
    }
}
