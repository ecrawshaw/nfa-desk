import Foundation

struct InventoryItem: Decodable, Identifiable, Hashable {
    let id: String
    let serial: String
    let kind: String
    let caliber: String
    let length: String
    let status: String
    let filed: String
    let approved: String
    let application: String
    let eform: String
    let conditions: String
    let design: String
    /// The item's own model (preset rows); empty = the trust default or N/A.
    var model: String = ""
    let built: Bool
    let pdf: String
    /// Marked approved by hand, with nothing from eForms recorded: can be undone.
    var manual = false

    var title: String { status.capitalized }
    var isWaiting: Bool { ["filed", "pending"].contains(status) }
    func matches(_ query: String) -> Bool {
        query.isEmpty || [serial, kind, caliber, design, status].contains {
            $0.localizedCaseInsensitiveContains(query)
        }
    }
    static func masked(_ value: String) -> String {
        value.count > 4 ? "…" + value.suffix(4) : value
    }
}

struct Snapshot: Decodable {
    var items: [InventoryItem] = []
    var remote = false
    var seen = ""
    var configured = false
}

enum Section: String, CaseIterable, Identifiable {
    case inventory = "Inventory", approvals = "Approvals", cleoPackets = "CLEO packets"
    case presets = "Presets", documents = "Documents"
    var id: String { rawValue }
    var icon: String {
        switch self {
        case .inventory: "rectangle.split.3x1"
        case .approvals: "checkmark.circle"
        case .cleoPackets: "envelope"
        case .presets: "square.grid.2x2"
        case .documents: "folder"
        }
    }
}

enum Workflow: String {
    case menu, settings, add, approvals, practice, check, export, backup, install, file, resolve
    var title: String {
        switch self {
        case .menu: "eForms menu"
        case .settings: "Settings"
        case .add: "Add an item"
        case .approvals: "Check approvals"
        case .practice: "Practice run"
        case .check: "Check setup"
        case .export: "Export inventory"
        case .backup: "Back up records"
        case .install: "Install dependencies"
        case .file: "File queued items"
        case .resolve: "Resolve a pending row"
        }
    }
}

/// Shared pipeline vocabulary: an interrupted run is never presented as a filed application.
extension InventoryItem {
    var pipelineStatus: String {
        switch status {
        case "", "queued": "Queued"
        case "filed": "Pending"
        case "approved": built ? "Built" : "Approved"
        default: "Needs attention"
        }
    }
    var displayModel: String {
        let name = model.trimmingCharacters(in: .whitespacesAndNewlines)
        return name.isEmpty ? "N/A" : name
    }
    var sortableLength: Double { Double(length.trimmingCharacters(in: .whitespaces)) ?? -.infinity }
    private func parseDate(_ value: String) -> Date? {
        guard !value.isEmpty else { return nil }
        if let date = ISO8601DateFormatter().date(from: value) { return date }
        let parser = DateFormatter()
        parser.locale = Locale(identifier: "en_US_POSIX")
        for format in ["yyyy-MM-dd", "MM/dd/yyyy", "MMM d, yyyy", "yyyy-MM-dd HH:mm:ss"] {
            parser.dateFormat = format
            if let date = parser.date(from: value) { return date }
        }
        return nil
    }
    var filedSortDate: Date { parseDate(filed) ?? .distantPast }
    var approvedSortDate: Date { parseDate(approved) ?? .distantPast }
    var filingAge: Int? {
        parseDate(filed).map { max(0, Calendar.current.dateComponents([.day], from: Calendar.current.startOfDay(for: $0), to: Date()).day ?? 0) }
    }
}

/// Older snapshots do not include the per-item model field. Keep those records readable.
extension InventoryItem {
    private enum RecordKeys: String, CodingKey {
        case id, serial, kind, caliber, length, status, filed, approved, application, eform, conditions, design, model, built, pdf, manual
    }
    init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: RecordKeys.self)
        id = try values.decode(String.self, forKey: .id)
        serial = try values.decode(String.self, forKey: .serial)
        kind = try values.decode(String.self, forKey: .kind)
        caliber = try values.decode(String.self, forKey: .caliber)
        length = try values.decode(String.self, forKey: .length)
        status = try values.decode(String.self, forKey: .status)
        filed = try values.decode(String.self, forKey: .filed)
        approved = try values.decode(String.self, forKey: .approved)
        application = try values.decode(String.self, forKey: .application)
        eform = try values.decode(String.self, forKey: .eform)
        conditions = try values.decode(String.self, forKey: .conditions)
        design = try values.decode(String.self, forKey: .design)
        model = try values.decodeIfPresent(String.self, forKey: .model) ?? ""
        built = try values.decode(Bool.self, forKey: .built)
        pdf = try values.decode(String.self, forKey: .pdf)
        manual = try values.decodeIfPresent(Bool.self, forKey: .manual) ?? false
    }
}
