import Foundation
import Darwin

struct ManagedHelper {
    static let bundleInfo = ".nfa-desk-bundle"
    static let manifest = ".nfa-desk-manifest"
    static let pending = ".nfa-desk-manifest-pending"
    static let marker = ".nfa-desk-managed"
    private static let migration = ".nfa-desk-migration"
    private static let migrationPending = ".nfa-desk-migration-pending"
    private static let records = ["data", "forms", "out", ".browser-profile"]
    private static let protected = Set(records + ["files", ".venv", ".uv"])
    private static let fm = FileManager.default

    static var userFolder: URL {
        fm.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support/NFA Desk/helper", isDirectory: true)
    }

    let bundle: URL
    let folder: URL

    var isBundled: Bool {
        do {
            switch try Self.kind(bundle) {
            case nil: return false
            case .directory: return try Self.kind(bundle.appendingPathComponent(Self.bundleInfo)) != nil
            default: return true
            }
        } catch { return true }
    }

    /// The lock covers both transactions, including their recovery on the next launch.
    func prepare(olderWorkspaces: () -> [URL]) throws -> URL? {
        guard try Self.kind(bundle) == .directory else { throw UnsafePath(bundle.path) }
        let parent = folder.deletingLastPathComponent()
        try Self.fm.createDirectory(at: parent, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        let lock = parent.appendingPathComponent(".nfa-desk-helper.lock")
        let fd = open(lock.path, O_CREAT | O_RDWR | O_NOFOLLOW | O_NONBLOCK, 0o600)
        guard fd >= 0 else { throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO) }
        defer { close(fd) }
        guard flock(fd, LOCK_EX | LOCK_NB) == 0 else { throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO) }
        switch try Self.kind(folder) {
        case nil: try Self.fm.createDirectory(at: folder, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
        case .directory: break
        default: throw UnsafePath(folder.path)
        }
        let writer = Writer(parent: parent)
        defer { writer.cleanUp() }
        try synchronize(writer)
        return try migrate(writer, olderWorkspaces: olderWorkspaces)
    }

    private func synchronize(_ writer: Writer) throws {
        let infoURL = bundle.appendingPathComponent(Self.bundleInfo)
        guard let info = try Self.readFile(infoURL) else { throw UnsafePath(infoURL.path) }
        let files = try Self.bundledFiles(in: bundle)
        let manifest = folder.appendingPathComponent(Self.manifest)
        let pending = folder.appendingPathComponent(Self.pending)
        let infoCopy = folder.appendingPathComponent(Self.bundleInfo)
        let marker = folder.appendingPathComponent(Self.marker)
        let previous = try Self.readManifest(manifest)
        let journal = try Self.readManifest(pending)
        let owned = (previous ?? []).union(journal ?? [])
        let current = Set(files)
        try Self.validateAliases(owned.union(current))

        var existing = Set<String>()
        var removeFirst = Set<String>()
        var directoriesToRemove: [URL] = []
        for path in owned.union(current) {
            let (url, blocker) = try inspect(path, owned: owned)
            if let blocker {
                if current.contains(path) { removeFirst.insert(blocker) }
                continue
            }
            switch try Self.kind(url) {
            case .file where owned.contains(path): existing.insert(path)
            case .directory where current.contains(path):
                try planDirectoryRemoval(path, stale: owned.subtracting(current), files: &removeFirst, directories: &directoriesToRemove)
            case .directory, nil: break
            default: throw UnsafePath(url.path)
            }
        }
        let installedInfo = try Self.readFile(infoCopy)
        let installedMarker = try Self.readFile(marker)
        if journal == nil, previous == current, installedInfo == info, installedMarker != nil, existing == current { return }

        // Record ownership before creating files. A retry with a newer bundle can still remove partial additions.
        try writer.write(JSONEncoder().encode(owned.union(current).sorted()), to: pending)
        for path in removeFirst { try removeFile(folder.appendingPathComponent(path)) }
        for directory in directoriesToRemove {
            guard rmdir(directory.path) == 0 else { throw Self.posixError() }
        }
        for path in files {
            let destination = folder.appendingPathComponent(path)
            try writer.copy(bundle.appendingPathComponent(path), to: destination, overwrite: owned.contains(path))
        }
        for path in existing.subtracting(current).subtracting(removeFirst) {
            try removeFile(folder.appendingPathComponent(path))
        }
        try writer.write(Data(), to: marker)
        try writer.write(info, to: infoCopy)
        try writer.write(JSONEncoder().encode(files), to: manifest)
        try removeFile(pending)
    }

    private func inspect(_ path: String, owned: Set<String>) throws -> (URL, String?) {
        let parts = try Self.components(path)
        var prefix: [String] = []
        var url = folder
        for part in parts.dropLast() {
            prefix.append(part)
            url.appendPathComponent(part)
            guard let kind = try Self.kind(url), kind != .directory else { continue }
            let blocker = prefix.joined(separator: "/")
            guard kind == .file, owned.contains(blocker) else { throw UnsafePath(url.path) }
            return (url, blocker)
        }
        return (url.appendingPathComponent(parts.last!), nil)
    }

    private func planDirectoryRemoval(_ path: String, stale: Set<String>, files: inout Set<String>, directories: inout [URL]) throws {
        let directory = folder.appendingPathComponent(path)
        let prefix = path + "/"
        guard stale.contains(where: { $0.hasPrefix(prefix) }) else { throw UnsafePath(directory.path) }
        for name in try Self.fm.contentsOfDirectory(atPath: directory.path) {
            let child = prefix + name
            let url = directory.appendingPathComponent(name)
            switch try Self.kind(url) {
            case .file where stale.contains(child): files.insert(child)
            case .directory: try planDirectoryRemoval(child, stale: stale, files: &files, directories: &directories)
            default: throw UnsafePath(url.path)
            }
        }
        directories.append(directory)
    }

    private func removeFile(_ url: URL) throws {
        guard unlink(url.path) == 0 || errno == ENOENT else { throw Self.posixError() }
    }

    private func migrate(_ writer: Writer, olderWorkspaces: () -> [URL]) throws -> URL? {
        let done = folder.appendingPathComponent(Self.migration)
        let pending = folder.appendingPathComponent(Self.migrationPending)
        if try Self.readFile(done) != nil { return nil }
        let data = folder.appendingPathComponent("data")
        let dataKind = try Self.kind(data)
        let interrupted = try Self.readFile(pending)
        let old: URL
        if let saved = interrupted {
            let path = try JSONDecoder().decode(String.self, from: saved)
            guard path.hasPrefix("/") else { throw UnsafePath(path) }
            old = URL(fileURLWithPath: path, isDirectory: true)
        } else {
            if dataKind == .directory, try Self.kind(data.appendingPathComponent("trust.yaml")) != nil { return nil }
            guard let candidate = olderWorkspaces().first(where: { Self.hasRecords($0, outside: folder) }) else { return nil }
            old = candidate.standardizedFileURL
        }
        guard dataKind == nil || dataKind == .directory else { throw UnsafePath(data.path) }
        guard Self.hasRecords(old, outside: folder) else { throw UnsafePath(old.path) }
        if interrupted == nil { try writer.write(JSONEncoder().encode(old.path), to: pending) }
        for name in Self.records {
            try Self.copyRecords(from: old.appendingPathComponent(name), to: folder.appendingPathComponent(name), writer: writer)
        }
        try writer.write(Data(), to: done)
        try removeFile(pending)
        return old
    }

    private static func hasRecords(_ url: URL, outside folder: URL) -> Bool {
        let source = url.resolvingSymlinksInPath().standardizedFileURL.path
        let destination = folder.resolvingSymlinksInPath().standardizedFileURL.path
        guard source != destination, !destination.hasPrefix(source + "/"), !source.hasPrefix(destination + "/"),
              (try? kind(url)) == .directory else { return false }
        let data = url.appendingPathComponent("data")
        return (try? kind(data)) == .directory && (try? kind(data.appendingPathComponent("trust.yaml"))) == .file
    }

    private static func copyRecords(from source: URL, to destination: URL, writer: Writer) throws {
        switch try kind(source) {
        case .directory:
            if let existing = try kind(destination) {
                guard existing == .directory else { return }
            } else {
                try fm.createDirectory(at: destination, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
            }
            for name in try fm.contentsOfDirectory(atPath: source.path) {
                try copyRecords(from: source.appendingPathComponent(name), to: destination.appendingPathComponent(name), writer: writer)
            }
        case .file:
            if try kind(destination) == nil { try writer.copy(source, to: destination, overwrite: false) }
        default: break // Browser profiles may contain symlinks and sockets.
        }
    }

    private static func bundledFiles(in bundle: URL) throws -> [String] {
        func list(_ directory: URL, prefix: String) throws -> [String] {
            var result: [String] = []
            for name in try fm.contentsOfDirectory(atPath: directory.path) {
                if prefix.isEmpty && name == bundleInfo { continue }
                let path = prefix + name
                _ = try components(path)
                let item = directory.appendingPathComponent(name)
                switch try kind(item) {
                case .file: result.append(path)
                case .directory: result += try list(item, prefix: path + "/")
                default: throw UnsafePath(item.path)
                }
            }
            return result
        }
        return try list(bundle, prefix: "").sorted()
    }

    private static func readManifest(_ url: URL) throws -> Set<String>? {
        guard let bytes = try readFile(url) else { return nil }
        let paths = try JSONDecoder().decode([String].self, from: bytes)
        for path in paths { _ = try components(path) }
        return Set(paths)
    }

    private static func readFile(_ url: URL) throws -> Data? {
        guard let kind = try kind(url) else { return nil }
        guard kind == .file else { throw UnsafePath(url.path) }
        return try Data(contentsOf: url)
    }

    private static func components(_ path: String) throws -> [String] {
        let parts = path.components(separatedBy: "/")
        let top = parts[0].lowercased()
        guard !protected.contains(top), !top.hasPrefix(".nfa-desk-"), parts.allSatisfy({ part in
            !part.isEmpty && part != "." && part != ".." && !part.hasSuffix(".") && !part.hasSuffix(" ") &&
                part.rangeOfCharacter(from: CharacterSet(charactersIn: "\\:\0")) == nil
        }) else { throw UnsafePath(path) }
        return parts
    }

    private static func validateAliases(_ paths: Set<String>) throws {
        var spellings: [String: String] = [:]
        for path in paths {
            var prefix = ""
            for part in try components(path) {
                prefix += "/" + part
                let key = prefix.lowercased()
                if let other = spellings.updateValue(prefix, forKey: key), other != prefix { throw UnsafePath(path) }
            }
        }
    }

    private enum Kind { case file, directory, other }

    private static func posixError() -> POSIXError { POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO) }

    private static func kind(_ url: URL) throws -> Kind? {
        var info = stat()
        if lstat(url.path, &info) != 0 {
            if errno == ENOENT { return nil }
            throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO)
        }
        switch info.st_mode & S_IFMT {
        case S_IFREG: return .file
        case S_IFDIR: return .directory
        default: return .other
        }
    }

    private struct UnsafePath: LocalizedError {
        let path: String
        init(_ path: String) { self.path = path }
        var errorDescription: String? { "Cannot use this helper path: \(path)" }
    }

    private final class Writer {
        let parent: URL
        private var stage: URL?
        init(parent: URL) { self.parent = parent }
        func cleanUp() { if let stage { try? fm.removeItem(at: stage) } }

        func copy(_ source: URL, to destination: URL, overwrite: Bool) throws {
            try publish(to: destination, overwrite: overwrite) { try fm.copyItem(at: source, to: $0) }
        }

        func write(_ bytes: Data, to destination: URL) throws {
            try publish(to: destination, overwrite: true) { try bytes.write(to: $0) }
        }

        private func publish(to destination: URL, overwrite: Bool, make: (URL) throws -> Void) throws {
            if stage == nil {
                let directory = parent.appendingPathComponent(".nfa-desk-stage-\(UUID().uuidString)")
                try fm.createDirectory(at: directory, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
                stage = directory
            }
            let temporary = stage!.appendingPathComponent("file")
            defer { try? fm.removeItem(at: temporary) }
            try make(temporary)
            try fm.createDirectory(at: destination.deletingLastPathComponent(), withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
            let result = overwrite ? rename(temporary.path, destination.path) : renamex_np(temporary.path, destination.path, UInt32(RENAME_EXCL))
            guard result == 0 else { throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO) }
        }
    }
}

enum WorkspaceDiscovery {
    static func isWorkspace(_ url: URL) -> Bool {
        ["src/ui.py", "src/atf.py", "install.sh", "requirements.txt"].allSatisfy {
            FileManager.default.fileExists(atPath: url.appendingPathComponent($0).path)
        }
    }

    static func nearby(_ directory: URL) -> [URL] {
        var candidate = directory
        var result: [URL] = []
        for _ in 0..<6 {
            result += [candidate, candidate.appendingPathComponent("eforms-form1", isDirectory: true)]
            candidate.deleteLastPathComponent()
        }
        return result
    }

    static func find(override: String?, saved: String?, directory: URL) -> URL? {
        let explicit = [override, saved].compactMap { $0 }.map { URL(fileURLWithPath: $0) }
        return (explicit + nearby(directory)).first(where: isWorkspace)
    }
}
