import Foundation

/// Owns the process independently of the view, so navigating away cannot lose an installation.
@MainActor
final class SetupInstaller: ObservableObject {
    @Published var phase: InstallPhase = .starting
    @Published var log = ""
    @Published var running = false
    @Published var exitCode: Int32?
    private var process: Process?
    func run(workspace: URL) async -> Int32 {
        guard !running else { return -1 }
        phase = .starting; log = ""; exitCode = nil; running = true
        let child = Process(), pipe = Pipe()
        process = child
        child.executableURL = URL(fileURLWithPath: "/bin/bash")
        // Trace the installer's quiet pip commands too, so phases reflect actual work.
        child.arguments = ["-x", workspace.appendingPathComponent("install.sh").path]
        child.currentDirectoryURL = workspace
        var env = ProcessInfo.processInfo.environment
        env["PATH"] = workspace.appendingPathComponent(".venv/bin").path + ":/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin"
        env["LANG"] = "en_US.UTF-8"; env["PYTHONUNBUFFERED"] = "1"; env["NO_COLOR"] = "1"
        child.environment = env
        child.standardOutput = pipe; child.standardError = pipe; child.standardInput = FileHandle.nullDevice
        do {
            try child.run()
            // Read lines on a worker, publishing in order and draining before waiting for exit.
            let code = await Task.detached { [weak self] in
                var pending = Data()
                while true {
                    let bytes = pipe.fileHandleForReading.availableData
                    if bytes.isEmpty { break }
                    pending.append(bytes)
                    if let end = pending.lastIndex(of: 10) {
                        let text = String(decoding: pending[...end], as: UTF8.self)
                        pending.removeSubrange(...end)
                        await self?.append(text)
                    }
                }
                if !pending.isEmpty { await self?.append(String(decoding: pending, as: UTF8.self)) }
                child.waitUntilExit()
                return child.terminationStatus
            }.value
            exitCode = code; running = false; process = nil
            if code == 0 { phase = .complete }
            return code
        } catch {
            append(error.localizedDescription); exitCode = -1; running = false; process = nil
            return -1
        }
    }
    private func append(_ text: String) {
        log += text
        for line in text.components(separatedBy: .newlines) { phase = .parse(line, current: phase) }
    }
    func interrupt() { if process?.isRunning == true { process?.terminate() } }
}
