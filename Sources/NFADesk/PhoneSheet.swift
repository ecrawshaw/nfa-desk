import AppKit
import CoreImage.CIFilterBuiltins
import SwiftUI

/// Inventory > Open on my phone: runs the helper's phone page (`atf.py serve`) while this sheet is open. The link
/// carries this run's key and stops working when the sheet closes (SIGINT = the server's own Ctrl-C shutdown).
@MainActor
final class PhoneServer: ObservableObject {
    @Published private(set) var link = ""
    @Published private(set) var events: [String] = []
    @Published private(set) var error: String?
    @Published private(set) var running = false
    private var process: Process?

    func start(workspace: URL) {
        guard process == nil else { return }
        let p = Process(), out = Pipe()
        p.executableURL = workspace.appendingPathComponent(".venv/bin/python")
        p.arguments = [workspace.appendingPathComponent("src/atf.py").path, "serve"]
        p.currentDirectoryURL = workspace
        var env = ProcessInfo.processInfo.environment
        env["PYTHONUNBUFFERED"] = "1"
        env["PYTHONIOENCODING"] = "utf-8"
        p.environment = env
        p.standardOutput = out
        p.standardError = out
        p.standardInput = FileHandle.nullDevice
        out.fileHandleForReading.readabilityHandler = { [weak self] handle in
            let data = handle.availableData
            guard !data.isEmpty else { handle.readabilityHandler = nil; return }
            let text = String(decoding: data, as: UTF8.self)
            Task { @MainActor in self?.receive(text) }
        }
        p.terminationHandler = { [weak self] proc in
            Task { @MainActor in
                self?.running = false
                self?.process = nil
                if proc.terminationStatus != 0 && proc.terminationReason != .uncaughtSignal && self?.link.isEmpty == true {
                    self?.error = "The phone page couldn't start. Check setup, or run Install / repair dependencies."
                }
            }
        }
        do {
            try p.run()
            process = p
            running = true
        } catch { self.error = error.localizedDescription }
    }

    func stop() {
        process?.interrupt()
    }

    private func receive(_ text: String) {
        for line in text.split(separator: "\n").map(String.init) {
            if let range = line.range(of: "Open on your phone (same Wi-Fi): ") {
                link = String(line[range.upperBound...]).trimmingCharacters(in: .whitespaces)
            } else if line.hasPrefix("  phone: ") {
                events.append(String(line.dropFirst(9)))
                if events.count > 20 { events.removeFirst() }
            }
        }
    }

    var qr: NSImage? {
        guard !link.isEmpty else { return nil }
        let filter = CIFilter.qrCodeGenerator()
        filter.message = Data(link.utf8)
        filter.correctionLevel = "M"
        guard let image = filter.outputImage?.transformed(by: CGAffineTransform(scaleX: 8, y: 8)) else { return nil }
        let rep = NSCIImageRep(ciImage: image)
        let out = NSImage(size: rep.size)
        out.addRepresentation(rep)
        return out
    }
}

struct PhoneSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @StateObject private var server = PhoneServer()

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Your inventory on your phone").font(.title2.bold())
            if let image = server.qr {
                HStack(alignment: .top, spacing: 20) {
                    Image(nsImage: image).interpolation(.none).resizable().frame(width: 220, height: 220)
                    VStack(alignment: .leading, spacing: 10) {
                        Text("Scan it with your phone's camera, or open:")
                        Text(server.link).font(.system(.callout, design: .monospaced)).textSelection(.enabled)
                        Button("Copy link") {
                            NSPasteboard.general.clearContents()
                            NSPasteboard.general.setString(server.link, forType: .string)
                        }
                        Text("Your phone must be on the same Wi-Fi. The page can mark approved suppressors built (or clear that); everything else is view only. The link stops working when you close this.")
                            .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                        Text("Safari: Share > Add to Home Screen. If nothing loads, allow Python through the firewall.")
                            .font(.caption).foregroundStyle(.secondary)
                    }
                }
            } else if server.error == nil {
                HStack { ProgressView().controlSize(.small); Text("Starting…") }
            }
            ForEach(server.events, id: \.self) { Label($0, systemImage: "iphone").font(.callout) }
            if let error = server.error { Text(error).foregroundStyle(.red) }
            Spacer(minLength: 0)
            HStack {
                Spacer()
                Button("Stop sharing") { server.stop(); model.refresh(); dismiss() }.keyboardShortcut(.cancelAction)
            }
        }
        .padding(24).frame(width: 640, height: 420)
        .interactiveDismissDisabled()
        .task { if let workspace = model.workspace { server.start(workspace: workspace) } }
        .onDisappear { server.stop() }
    }
}
