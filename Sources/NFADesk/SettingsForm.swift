import AppKit
import SwiftUI
import UniformTypeIdentifiers

struct SettingsPayload: Decodable {
    let exists: Bool
    let settings: JSONValue
    let template: Bool
    let applicant_type: String
    let options: SettingsOptions
}

struct SettingsValidation: Decodable {
    struct Document: Decodable {
        let key: String
        let level: String
        let detail: String
    }
    var errors: [String] = []
    var documents: [Document] = []
}

struct SettingsOptions: Decodable {
    struct Question: Decodable, Identifiable {
        let id: String
        let text: String
    }
    var states: [String] = []
    var races: [String] = []
    var suffixes: [String] = []
    var sexes: [String] = []
    var questions: [Question] = []
    var default_description = ""
    var description_max = 100
    var generator_url = ""
    var disclaimer = ""
}

@MainActor
final class SettingsForm: ObservableObject {
    @Published var settings: JSONValue = .object([:]) { didSet { draftChanged?() } }
    @Published var options = SettingsOptions()
    @Published var exists = true
    @Published var templateExists = false
    @Published var newTemplate = "" { didSet { draftChanged?() } }
    @Published var copies: [String: String] = [:] { didSet { draftChanged?() } }
    @Published var accepted = false { didSet { draftChanged?() } }
    @Published var busy = false
    @Published var loaded = false
    @Published var error: String?
    @Published var problems: [String] = []
    @Published var saved = false
    @Published var revision = UUID()
    @Published var templateAnswers: [String: JSONValue] = [:]
    /// CLEO copies made by the in-app 5320.23 builder (person index -> PDF), set right after the next save, once that
    /// person's ATF copy is saved (cleo_copy_set test-stamps against it).
    var pendingCleo: [Int: String] = [:]
    var draftChanged: (() -> Void)?
    @Published var validation = SettingsValidation()
    func parameters() throws -> [String: Any] {
        ["settings": try settings.foundationObject(), "new_template": newTemplate,
         "copies": copies, "accept_disclaimer": accepted]
    }
    @discardableResult func validate(_ model: AppModel) async -> Bool {
        let draftSettings = settings, template = newTemplate, selectedCopies = copies
        do {
            let result = try await model.engine("settings_validate", parameters(), as: SettingsValidation.self)
            guard settings == draftSettings, newTemplate == template, copies == selectedCopies else { return false }
            validation = result; error = nil
            return result.errors.isEmpty
        } catch {
            if !Task.isCancelled { self.error = error.localizedDescription }
            return false
        }
    }
    private var baseline: JSONValue = .object([:])

    var dirty: Bool { loaded && (settings != baseline || !newTemplate.isEmpty || !copies.isEmpty || accepted) }
    var isTrust: Bool { text("applicant_type") != "individual" }
    func text(_ path: String) -> String { settings.value(at: path)?.string ?? "" }
    func set(_ value: JSONValue, _ path: String) { settings.set(value, at: path); saved = false }
    func binding(_ path: String, uppercase: Bool = false) -> Binding<String> {
        Binding(get: { self.text(path) }, set: { self.set(.string(uppercase ? $0.uppercased() : $0), path) })
    }

    func load(_ model: AppModel) async {
        busy = true
        defer { busy = false }
        do {
            let result = try await model.engine("settings_get", as: SettingsPayload.self)
            install(result)
            error = nil; problems = []; saved = false
        } catch { self.error = error.localizedDescription }
    }

    private func install(_ result: SettingsPayload) {
        settings = result.settings; baseline = result.settings
        options = result.options; exists = result.exists; templateExists = result.template
        newTemplate = ""; copies = [:]; accepted = false; templateAnswers = [:]
        loaded = true; revision = UUID()
        if text("applicant_type").isEmpty { set(.string(result.applicant_type), "applicant_type") }
        for (path, value) in [("firearm.model", "N/A"), ("firearm.overall_length", "12"), ("files.trust_document_desc", "TRUST"),
                              ("firearm.description", options.default_description)] where text(path).isEmpty {
            set(.string(value), path)
        }
    }

    func readTemplate(_ path: String, model: AppModel) async {
        newTemplate = path; templateAnswers = [:]; saved = false
        busy = true
        defer { busy = false }
        do { templateAnswers = try await Self.answers(path, person: false, model: model); error = nil }
        catch { self.error = error.localizedDescription }
    }

    static func answers(_ path: String, person: Bool, model: AppModel) async throws -> [String: JSONValue] {
        struct Read: Decodable { let values: [String: JSONValue] }
        return try await model.engine("settings_read_template", ["path": path, "person": person], as: Read.self).values
    }

    func applyTemplate(_ answers: [String: JSONValue], person index: Int = 0, replacing: Bool = true) {
        for (path, value) in answers {
            let destination = index == 0 ? path : "responsible_persons.\(index).\(path)"
            if replacing || text(destination).isEmpty || (!exists && destination == "firearm.model") { set(value, destination) }
        }
        revision = UUID()
    }
    func fillTemplate() {
        applyTemplate(templateAnswers)
        templateAnswers = [:]
    }

    func save(_ model: AppModel) async {
        busy = true; error = nil; saved = false; problems = []
        defer { busy = false }
        do {
            struct Saved: Decodable { let problems: [String] }
            guard await validate(model) else {
                error = validation.errors.joined(separator: "\n"); return
            }
            let result = try await model.engine("settings_save", parameters(), as: Saved.self)
            // Read the engine's normalized result, including generated person template names.
            let notifyDraft = draftChanged; draftChanged = nil
            exists = true
            do { install(try await model.engine("settings_get", as: SettingsPayload.self)) }
            catch {
                baseline = settings
                self.error = "Settings saved, but could not reload: \(error.localizedDescription)"
            }
            draftChanged = notifyDraft; draftChanged?()
            var problems = result.problems
            struct CleoSet: Decodable { let warning: String? }
            for (index, cleo) in pendingCleo.sorted(by: { $0.key < $1.key }) {
                do { _ = try await model.engine("cleo_copy_set", ["person": index + 1, "path": cleo], as: CleoSet.self) }
                catch { problems.append("CLEO copy not added: \(error.localizedDescription)") }
            }
            pendingCleo = [:]
            self.problems = problems; saved = true
            model.didWrite("Settings saved")
            model.loadOverview()
        } catch { self.error = error.localizedDescription.replacingOccurrences(of: "; ", with: "\n") }
    }

    func removePerson(_ index: Int) {
        var people = settings.value(at: "responsible_persons")?.array ?? []
        guard people.indices.contains(index), index > 0 else { return }
        people.remove(at: index)
        set(.array(people), "responsible_persons")
        var shifted: [String: String] = [:]
        for (key, path) in copies {
            guard let number = Int(key), number != index + 1 else { continue }
            shifted[String(number > index + 1 ? number - 1 : number)] = path
        }
        copies = shifted
    }
}

@MainActor
func chooseSettingsFile(_ extensions: [String]) -> String? {
    let panel = NSOpenPanel()
    panel.canChooseDirectories = false
    panel.allowsMultipleSelection = false
    panel.allowedContentTypes = extensions.compactMap { UTType(filenameExtension: $0) }
    return panel.runModal() == .OK ? panel.url?.path : nil
}

struct SettingsFileRow: View {
    let title: String
    @Binding var path: String
    var extensions: [String] = []
    var workspace: URL?
    var chosen: ((String) -> Void)?
    var body: some View {
        HStack {
            TextField(title, text: $path)
            Button("Choose…") {
                if let file = chooseSettingsFile(extensions) { path = file; chosen?(file) }
            }
            Button("Show") {
                let expanded = (path as NSString).expandingTildeInPath
                let url = expanded.hasPrefix("/") ? URL(fileURLWithPath: expanded) :
                    (workspace ?? URL(fileURLWithPath: FileManager.default.currentDirectoryPath)).appendingPathComponent(expanded)
                NSWorkspace.shared.activateFileViewerSelecting([url])
            }.disabled(path.isEmpty)
        }
    }
}

/// Shared demographic controls, operating on either you or a sheet's local person draft.
struct SettingsPersonFields: View {
    @Binding var person: JSONValue
    let options: SettingsOptions
    var full = false
    func text(_ path: String) -> Binding<String> {
        Binding(get: { person.value(at: path)?.string ?? "" }, set: { person.set(.string($0), at: path) })
    }
    var bornInUS: Binding<Bool> {
        Binding(get: {
            let country = person.value(at: "place_of_birth.country")?.string.trimmingCharacters(in: .whitespacesAndNewlines).uppercased() ?? ""
            return ["", "US", "USA", "UNITED STATES", "UNITED STATES OF AMERICA"].contains(country)
        }, set: { person.set(.string($0 ? "United States of America" : ""), at: "place_of_birth.country")
            person.set(.string(""), at: "place_of_birth.state")
        })
    }
    @State private var foreignBirth: Bool?
    var body: some View {
        Group {
            if full {
                TextField("Title", text: text("title"))
                TextField("First name", text: text("first_name"))
                TextField("Middle name", text: text("middle_name"))
                TextField("Last name", text: text("last_name"))
                SettingsPicker(title: "Suffix", selection: text("suffix"), choices: options.suffixes)
                TextField("Email", text: text("email"))
            }
            TextField("Date of birth (MM/DD/YYYY)", text: text("dob"))
            SettingsPicker(title: "Sex", selection: text("sex"), choices: options.sexes)
            LabeledContent("Race / ethnicity") {
                VStack(alignment: .leading) {
                    ForEach(options.races, id: \.self) { race in
                        Toggle(race, isOn: Binding(get: {
                            let value = person.value(at: "race") ?? .null
                            return value.string == race || value.array.contains(.string(race))
                        }, set: { selected in
                            let value = person.value(at: "race") ?? .null
                            var races = value.array.isEmpty ? (value.string.isEmpty ? [] : [value.string]) : value.array.map(\.string)
                            races.removeAll { $0 == race }
                            if selected { races.append(race) }
                            person.set(races.count == 1 ? .string(races[0]) : .array(races.map(JSONValue.string)), at: "race")
                        })).toggleStyle(.checkbox)
                    }
                }
            }
            Toggle("Born in the US", isOn: Binding(get: { !(foreignBirth ?? !bornInUS.wrappedValue) }, set: {
                foreignBirth = !$0; bornInUS.wrappedValue = $0
            }))
            if !(foreignBirth ?? !bornInUS.wrappedValue) {
                SettingsPicker(title: "State of birth", selection: text("place_of_birth.state"), choices: options.states)
            } else {
                TextField("Country of birth", text: Binding(get: { text("place_of_birth.country").wrappedValue }, set: {
                    person.set(.string($0.uppercased()), at: "place_of_birth.country")
                }))
            }
            if full {
                TextField("Home street", text: text("home_address.street"))
                TextField("Home ZIP", text: text("home_address.zip"))
                TextField("Home city", text: text("home_address.city"))
            }
            SettingsPicker(title: "State of residence", selection: text("home_address.state"), choices: options.states)
        }
        .onChange(of: person.value(at: "place_of_birth")) { _, _ in
            let country = person.value(at: "place_of_birth.country")?.string ?? ""
            if !country.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { foreignBirth = !bornInUS.wrappedValue }
        }
    }
}

struct SettingsPicker: View {
    let title: String
    @Binding var selection: String
    let choices: [String]
    var body: some View {
        Picker(title, selection: $selection) {
            Text(title == "Suffix" ? "(none)" : "Choose…").tag("")
            if !selection.isEmpty && !choices.contains(selection) { Text(selection).tag(selection) }
            ForEach(choices, id: \.self) { Text($0).tag($0) }
        }
    }
}

/// NSSegmentedControl explicitly supports no selected segment for an unanswered question.
struct SettingsAnswerPicker: NSViewRepresentable {
    @Binding var answer: String
    let label: String
    func makeCoordinator() -> Coordinator { Coordinator($answer) }
    func makeNSView(context: Context) -> NSSegmentedControl {
        NSSegmentedControl(labels: ["No", "Yes"], trackingMode: .selectOne,
                           target: context.coordinator, action: #selector(Coordinator.selectAnswer(_:)))
    }
    func updateNSView(_ control: NSSegmentedControl, context: Context) {
        context.coordinator.answer = $answer
        control.selectedSegment = answer == "No" ? 0 : (answer == "Yes" ? 1 : -1)
        control.setAccessibilityLabel(label)
        control.isEnabled = context.environment.isEnabled
    }
    final class Coordinator: NSObject {
        var answer: Binding<String>
        init(_ answer: Binding<String>) { self.answer = answer }
        @objc func selectAnswer(_ control: NSSegmentedControl) {
            answer.wrappedValue = control.selectedSegment == 0 ? "No" : "Yes"
        }
    }
}

struct SettingsCleoFields: View {
    @ObservedObject var form: SettingsForm
    var body: some View {
        Group {
            TextField("Department", text: form.binding("cleo.department"))
            TextField("Official", text: form.binding("cleo.official"))
            TextField("Title", text: form.binding("cleo.title"))
            TextField("Street", text: form.binding("cleo.address.street"))
            TextField("ZIP", text: form.binding("cleo.address.zip"))
            TextField("City", text: form.binding("cleo.address.city"))
            TextField("County (without County)", text: form.binding("cleo.address.county"))
            SettingsPicker(title: "State", selection: form.binding("cleo.address.state"), choices: form.options.states)
        }
    }
}

struct SettingsOptionsFields: View {
    @ObservedObject var form: SettingsForm
    private func flag(_ key: String) -> Binding<Bool> {
        Binding(get: { form.settings.value(at: key) != .bool(false) },
                set: { form.set(.bool($0), key) })
    }
    var body: some View {
        Group {
            Toggle("Put the serial in eForms' Internal Control Number (makes the dashboard searchable by serial)", isOn: flag("icn_serial"))
            Toggle("Make the CLEO packet right after each batch (off: Advanced > Make CLEO packets, for several batches)", isOn: flag("cleo_packet_after_batch"))
            Toggle("Check for new versions", isOn: flag("update_check"))
            HStack {
                TextField("Backup folder (optional: a USB drive or cloud folder)", text: form.binding("backup_folder"))
                Button("Choose…") {
                    let panel = NSOpenPanel()
                    panel.canChooseFiles = false
                    panel.canChooseDirectories = true
                    if panel.runModal() == .OK, let url = panel.url { form.set(.string(url.path), "backup_folder") }
                }
            }
        }
    }
}

struct SettingsSupportingDocumentsFields: View {
    @ObservedObject var form: SettingsForm
    let workspace: URL?
    var body: some View {
        Group {
            ForEach(Array((form.settings.value(at: "docs")?.array ?? []).indices), id: \.self) { index in
                VStack(alignment: .leading) {
                    SettingsFileRow(title: "Supporting document", path: form.binding("docs.\(index).path"), workspace: workspace)
                    HStack {
                        TextField("Description", text: form.binding("docs.\(index).description", uppercase: true))
                        Button("Remove", role: .destructive) {
                            var docs = form.settings.value(at: "docs")?.array ?? []
                            docs.remove(at: index); form.set(.array(docs), "docs")
                        }
                    }
                }
            }
            Button("Add Supporting Document") {
                var docs = form.settings.value(at: "docs")?.array ?? []
                docs.append(.object(["path": .string(""), "description": .string("")]))
                form.set(.array(docs), "docs")
            }
        }
    }
}
