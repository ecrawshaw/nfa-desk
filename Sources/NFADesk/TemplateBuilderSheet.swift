import AppKit
import SwiftUI

/// Makes a signed 5320.23 template (ATF copy + CLEO copy) in the app: the helper's build_5320 through the engine's
/// template_form / template_check / template_build. The SSN box is optional; its value lives only in this sheet's
/// state and the one template_build call, and is printed on the ATF copy (never saved in settings).
struct TemplateBuilt: Decodable, Equatable {
    let atf: String
    let cleo: String
    let previews: [String]
}

struct TemplateBuilderTarget: Identifiable {
    let id: Int  // person index, 0 = you
}

private struct BuilderField: Decodable, Identifiable {
    let key: String
    let label: String
    let kind: String
    let required: Bool
    let choices: [String]?
    var id: String { key }
}

private struct BuilderGroup: Decodable, Identifiable {
    let title: String
    let note: String?
    let fields: [BuilderField]
    var id: String { title }
}

private struct BuilderForm: Decodable {
    let groups: [BuilderGroup]
    let values: [String: JSONValue]
}

struct TemplateBuilderSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let person: Int
    let known: [String: String]
    let onUse: (TemplateBuilt) -> Void

    @State private var groups: [BuilderGroup] = []
    @State private var text: [String: String] = [:]
    @State private var multi: [String: Set<String>] = [:]
    @State private var strokes: [[CGPoint]] = []
    @State private var problems: [String] = []
    @State private var built: TemplateBuilt?
    @State private var loadError: String?
    @State private var working = false

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Make your 5320.23 template").font(.title2.bold())
            Text("Answer once, sign, and the app makes the ATF copy and the CLEO copy. Each filing stamps the serial, caliber and date.")
                .foregroundStyle(.secondary)
            if let built { preview(built) } else if let loadError { Text(loadError).foregroundStyle(.red); Spacer() }
            else if groups.isEmpty { ProgressView("Loading the questionnaire…").frame(maxWidth: .infinity, maxHeight: .infinity) }
            else { editor }
            HStack {
                Spacer()
                if built != nil {
                    Button("Back to edit") { built = nil }
                    Button("Use this template") { if let built { onUse(built) }; dismiss() }.keyboardShortcut(.defaultAction)
                } else {
                    Button("Cancel", role: .cancel) { dismiss() }.keyboardShortcut(.cancelAction).disabled(working)
                    Button(working ? "Making…" : "Make the PDFs") { Task { await build() } }
                        .keyboardShortcut(.defaultAction).disabled(working || groups.isEmpty)
                }
            }
        }
        .padding(24)
        .frame(minWidth: 720, idealWidth: 760, minHeight: 640, idealHeight: 820)
        .task { await load() }
    }

    private var editor: some View {
        Form {
            ForEach(groups) { group in
                SwiftUI.Section {
                    if let note = group.note, !note.isEmpty { Text(note).font(.caption).foregroundStyle(.secondary) }
                    ForEach(group.fields) { field in fieldView(field) }
                } header: { Text(group.title) }
            }
            SwiftUI.Section {
                Text("Sign with your trackpad, mouse or pen, the way you sign on paper. It goes on the signature line of both copies.")
                    .font(.caption).foregroundStyle(.secondary)
                SignaturePadView(strokes: $strokes).frame(height: 150)
                Button("Clear signature") { strokes = [] }
            } header: { Text("Sign") }
            if !problems.isEmpty {
                SwiftUI.Section { ForEach(problems, id: \.self) { Text($0).foregroundStyle(.red) } }
            }
        }.formStyle(.grouped)
    }

    @ViewBuilder private func fieldView(_ field: BuilderField) -> some View {
        let label = field.required ? field.label : "\(field.label) · optional"
        switch field.kind {
        case "yesno", "choice":
            VStack(alignment: .leading, spacing: 6) {
                Text(label).fixedSize(horizontal: false, vertical: true)
                Picker(label, selection: textBinding(field.key)) {
                    ForEach(field.choices ?? [], id: \.self) { Text($0).tag($0) }
                }.pickerStyle(.segmented).labelsHidden().fixedSize()
            }
        case "multichoice":
            VStack(alignment: .leading, spacing: 4) {
                Text(label)
                ForEach(field.choices ?? [], id: \.self) { choice in
                    Toggle(choice, isOn: Binding(
                        get: { multi[field.key, default: []].contains(choice) },
                        set: { on in if on { multi[field.key, default: []].insert(choice) } else { multi[field.key]?.remove(choice) } }))
                }
            }
        case "secret":
            SecureField(label, text: textBinding(field.key))
        default:
            TextField(label, text: textBinding(field.key),
                      prompt: Text(field.kind == "date" ? "MM/DD/YYYY" : field.kind == "state" ? "e.g. GA" : field.kind == "zip" ? "5 digits" : ""))
        }
    }

    private func textBinding(_ key: String) -> Binding<String> {
        Binding(get: { text[key] ?? "" }, set: { text[key] = $0 })
    }

    private func preview(_ result: TemplateBuilt) -> some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 12) {
                Text("Check every answer. This is the ATF copy; the CLEO copy is the same without the SSN, UPIN and serial.")
                    .foregroundStyle(.secondary)
                ForEach(result.previews, id: \.self) { file in
                    if let image = NSImage(contentsOfFile: file) {
                        Image(nsImage: image).resizable().scaledToFit().border(Color.gray.opacity(0.5))
                    } else { Text("Couldn't show \(URL(fileURLWithPath: file).lastPathComponent)").foregroundStyle(.orange) }
                }
                Text("Saved in \(URL(fileURLWithPath: result.atf).deletingLastPathComponent().path)")
                    .font(.caption).foregroundStyle(.secondary).textSelection(.enabled)
            }
        }
    }

    private func load() async {
        guard groups.isEmpty else { return }
        do {
            let form = try await model.engine("template_form", ["person": person + 1], as: BuilderForm.self)
            for group in form.groups {
                for field in group.fields {
                    if field.kind == "multichoice" {
                        multi[field.key] = Set((form.values[field.key]?.array ?? []).compactMap { $0.string })
                    } else if let value = known[field.key], !value.isEmpty {
                        text[field.key] = value
                    } else if let value = form.values[field.key]?.string {
                        text[field.key] = value
                    }
                }
            }
            groups = form.groups
        } catch { loadError = error.localizedDescription }
    }

    private func answers() -> [String: Any] {
        var out: [String: Any] = [:]
        for group in groups {
            for field in group.fields {
                if field.kind == "multichoice" {
                    out[field.key] = (field.choices ?? []).filter { multi[field.key, default: []].contains($0) }
                } else {
                    out[field.key] = (text[field.key] ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
                }
            }
        }
        return out
    }

    private func build() async {
        guard !working else { return }
        working = true
        problems = []
        let signature = FileManager.default.temporaryDirectory.appendingPathComponent("nfa-desk-signature-\(UUID().uuidString).png")
        defer {
            try? FileManager.default.removeItem(at: signature)
            working = false
        }
        do {
            struct Checked: Decodable { let problems: [String] }
            let answers = answers()
            problems = try await model.engine("template_check", ["answers": answers], as: Checked.self).problems
            guard problems.isEmpty else { return }
            guard let png = SignaturePadView.png(strokes) else { problems = ["Sign in the box above first."]; return }
            try png.write(to: signature)
            built = try await model.engine("template_build", ["answers": answers, "signature": signature.path, "person": person + 1],
                                           as: TemplateBuilt.self)
        } catch { problems = [error.localizedDescription] }
    }

    /// Builder answers known from the (maybe unsaved) settings form for person `index`.
    @MainActor static func known(_ form: SettingsForm, person index: Int) -> [String: String] {
        let p = "responsible_persons.\(index)"
        func t(_ path: String) -> String { form.text(path).trimmingCharacters(in: .whitespaces) }
        var values = [
            "applicant_name": t("trust.name"),
            "name": ["first_name", "middle_name", "last_name", "suffix"].map { t("\(p).\($0)") }.filter { !$0.isEmpty }.joined(separator: " "),
            "street": t("\(p).home_address.street"), "city": t("\(p).home_address.city"), "state": t("\(p).home_address.state"),
            "zip": t("\(p).home_address.zip"), "email": t("\(p).email"), "dob": t("\(p).dob"), "model": t("firearm.model"),
            "birth_state": t("\(p).place_of_birth.state"),
        ]
        if index == 0 {
            for (key, path) in [("cleo_agency", "cleo.department"), ("cleo_official", "cleo.official"), ("cleo_title", "cleo.title"),
                                ("cleo_street", "cleo.address.street"), ("cleo_city", "cleo.address.city"),
                                ("cleo_state", "cleo.address.state"), ("cleo_zip", "cleo.address.zip")] {
                values[key] = t(path)
            }
        }
        return values.filter { !$0.value.isEmpty }
    }
}

/// Draw-to-sign box. png() writes only the inked area, transparent around it, at 3x.
struct SignaturePadView: View {
    @Binding var strokes: [[CGPoint]]

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 4).fill(Color.white)
            RoundedRectangle(cornerRadius: 4).stroke(Color.gray)
            GeometryReader { geo in
                Path { path in
                    path.move(to: CGPoint(x: 16, y: geo.size.height - 30))
                    path.addLine(to: CGPoint(x: geo.size.width - 16, y: geo.size.height - 30))
                }.stroke(Color.gray.opacity(0.4))
            }
            Self.ink(strokes).stroke(Color.black, style: StrokeStyle(lineWidth: 2.4, lineCap: .round, lineJoin: .round))
        }
        .contentShape(Rectangle())
        .gesture(DragGesture(minimumDistance: 0).onChanged { value in
            if value.translation == .zero || strokes.isEmpty { strokes.append([value.location]) }
            else { strokes[strokes.count - 1].append(value.location) }
        }.onEnded { _ in strokes.append([]) })
        .accessibilityLabel("Signature")
    }

    static func ink(_ strokes: [[CGPoint]], offset: CGPoint = .zero) -> Path {
        Path { path in
            for stroke in strokes where stroke.count > 1 {
                path.move(to: CGPoint(x: stroke[0].x - offset.x, y: stroke[0].y - offset.y))
                for point in stroke.dropFirst() { path.addLine(to: CGPoint(x: point.x - offset.x, y: point.y - offset.y)) }
            }
        }
    }

    @MainActor static func png(_ strokes: [[CGPoint]]) -> Data? {
        let points = strokes.filter { $0.count > 1 }.flatMap { $0 }
        guard let minX = points.map(\.x).min(), let maxX = points.map(\.x).max(),
              let minY = points.map(\.y).min(), let maxY = points.map(\.y).max() else { return nil }
        let pad: CGFloat = 6
        let size = CGSize(width: maxX - minX + 2 * pad, height: maxY - minY + 2 * pad)
        let view = ink(strokes, offset: CGPoint(x: minX - pad, y: minY - pad))
            .stroke(Color.black, style: StrokeStyle(lineWidth: 2.4, lineCap: .round, lineJoin: .round))
            .frame(width: size.width, height: size.height)
        let renderer = ImageRenderer(content: view)
        renderer.scale = 3
        guard let image = renderer.cgImage else { return nil }
        return NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])
    }
}
