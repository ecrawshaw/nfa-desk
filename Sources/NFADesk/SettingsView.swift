import AppKit
import SwiftUI
import UniformTypeIdentifiers

private struct SettingsPayload: Decodable {
    let exists: Bool
    let settings: JSONValue
    let template: Bool
    let applicant_type: String
    let options: SettingsOptions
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
    @Published var settings: JSONValue = .object([:])
    @Published var options = SettingsOptions()
    @Published var exists = true
    @Published var templateExists = false
    @Published var newTemplate = ""
    @Published var copies: [String: String] = [:]
    @Published var accepted = false
    @Published var busy = false
    @Published var loaded = false
    @Published var error: String?
    @Published var problems: [String] = []
    @Published var saved = false
    @Published var revision = UUID()
    @Published var templateAnswers: [String: JSONValue] = [:]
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
        for (path, value) in [("firearm.model", "N/A"), ("files.trust_document_desc", "TRUST"),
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

    func fillTemplate() {
        for (path, value) in templateAnswers { set(value, path) }
        templateAnswers = [:]
    }

    func save(_ model: AppModel) async {
        busy = true; error = nil; saved = false; problems = []
        defer { busy = false }
        do {
            struct Saved: Decodable { let problems: [String] }
            let result = try await model.engine("settings_save", ["settings": try settings.foundationObject(),
                "new_template": newTemplate, "copies": copies, "accept_disclaimer": accepted], as: Saved.self)
            // Read the engine's normalized result, including generated person template names.
            baseline = settings; newTemplate = ""; copies = [:]; accepted = false; exists = true
            do { install(try await model.engine("settings_get", as: SettingsPayload.self)) }
            catch { self.error = "Settings saved, but could not reload: \(error.localizedDescription)" }
            problems = result.problems; saved = true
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
private func chooseSettingsFile(_ extensions: [String]) -> String? {
    let panel = NSOpenPanel()
    panel.canChooseDirectories = false
    panel.allowsMultipleSelection = false
    panel.allowedContentTypes = extensions.compactMap { UTType(filenameExtension: $0) }
    return panel.runModal() == .OK ? panel.url?.path : nil
}

private struct SettingsFileRow: View {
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
private struct SettingsPersonFields: View {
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

private struct SettingsPicker: View {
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
private struct SettingsAnswerPicker: NSViewRepresentable {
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

struct SettingsView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @StateObject private var form = SettingsForm()
    @State private var discard = false
    @State private var pendingClose = false
    @State private var pendingSection: Section?
    @State private var currentSection: Section?
    @State private var personEdit: PersonEdit?
    @State private var removingPerson: Int?
    private struct PersonEdit: Identifiable {
        let id = UUID()
        let index: Int
        let value: JSONValue
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text("Settings").font(.system(size: 30, weight: .bold))
                if form.dirty { Text("Edited").foregroundStyle(.secondary) }
                Spacer()
                Button("Close") {
                    if form.dirty { pendingClose = true; discard = true } else { dismiss() }
                }
                if form.busy { ProgressView().controlSize(.small) }
                Button("Revert") { if form.dirty { discard = true } else { Task { await form.load(model) } } }
                Button("Save") { Task { await form.save(model) } }.keyboardShortcut("s", modifiers: .command)
                    .buttonStyle(.borderedProminent).disabled(!form.loaded || (!form.exists && !form.accepted))
            }.padding(24)
            if let error = form.error { Text(error).foregroundStyle(.red).textSelection(.enabled).padding(.horizontal, 24) }
            if form.saved {
                if form.problems.isEmpty { Label("Settings saved", systemImage: "checkmark.circle.fill").foregroundStyle(.green).padding(.horizontal, 24) }
                else { VStack(alignment: .leading) {
                    Text("Settings saved. These items still block filing:").font(.headline)
                    ForEach(Array(form.problems.enumerated()), id: \.offset) { _, problem in Text(problem) }
                }.foregroundStyle(.orange).textSelection(.enabled).padding(.horizontal, 24) }
            }
            if form.loaded { settingsForm } else if !form.busy { ContentUnavailableView("Settings unavailable", systemImage: "gearshape", description: Text("Check setup, then choose Revert to try again.")) }
        }
        .disabled(form.busy)
        .frame(minWidth: 620, minHeight: 500)
        .task { if !form.loaded { currentSection = model.section; await form.load(model) } }
        .interactiveDismissDisabled(form.dirty || form.busy)
        .background(SettingsCloseGuard(needsWarning: form.dirty || form.busy))
        .onChange(of: model.section) { old, next in
            guard form.dirty || form.busy else { currentSection = next; return }
            if next != currentSection { pendingSection = next; model.section = old; discard = true }
        }
        .alert("Discard unsaved changes?", isPresented: $discard) {
            Button("Keep Editing", role: .cancel) { pendingSection = nil; pendingClose = false }
            Button("Discard Changes", role: .destructive) {
                if pendingClose { pendingClose = false; dismiss(); return }
                let next = pendingSection; pendingSection = nil
                Task { await form.load(model)
                    if let next, form.error == nil { currentSection = next; model.section = next }
                }
            }
        } message: { Text("Your changes have not been saved.") }
        .confirmationDialog("Remove this responsible person?", isPresented: Binding(get: { removingPerson != nil }, set: { if !$0 { removingPerson = nil } })) {
            Button("Remove", role: .destructive) { if let index = removingPerson { form.removePerson(index) }; removingPerson = nil }
        }
        .sheet(item: $personEdit) { edit in
            SettingsPersonSheet(person: edit.value, copy: form.copies[String(edit.index + 1)] ?? "", options: form.options) { person, copy in
                form.set(person, "responsible_persons.\(edit.index)")
                form.copies[String(edit.index + 1)] = copy.isEmpty ? nil : copy
            }.environmentObject(model)
        }
    }

    private var settingsForm: some View {
        Form {
            if !form.exists {
                SwiftUI.Section("Before you begin") {
                    Text(form.options.disclaimer).textSelection(.enabled)
                    Toggle("I understand and accept", isOn: $form.accepted)
                }
            }
            SwiftUI.Section("Who files") {
                Picker("Applicant", selection: form.binding("applicant_type")) {
                    Text("Trust").tag("trust"); Text("Individual").tag("individual")
                }.pickerStyle(.segmented)
            }
            if form.isTrust { trustSections }
            SwiftUI.Section("You") {
                if !form.isTrust { TextField("Your title", text: form.binding("responsible_persons.0.title")) }
                SettingsPersonFields(person: Binding(get: { form.settings.value(at: "responsible_persons.0") ?? .object([:]) },
                    set: { form.set($0, "responsible_persons.0") }), options: form.options).id(form.revision)
            }
            if !form.isTrust { individualSection }
            cleoSection
            firearmSection
            filesSection
            if form.isTrust { peopleSection }
            if form.isTrust && form.exists { CleoCopiesSection() }
            optionsSection
        }.formStyle(.grouped)
    }

    @ViewBuilder private var trustSections: some View {
        SwiftUI.Section("Your 5320.23 template") {
            Text(!form.newTemplate.isEmpty ? "New template selected: \(form.newTemplate)" : (form.templateExists ? "Template exists" : "No template selected"))
            Button("Choose PDF…") {
                if let path = chooseSettingsFile(["pdf"]) { Task { await form.readTemplate(path, model: model) } }
            }
            if !form.templateAnswers.isEmpty {
                Button("Fill in \(form.templateAnswers.count) answers read from it") { form.fillTemplate() }
            }
            if let url = URL(string: form.options.generator_url) { Link("Create a 5320.23 template", destination: url) }
            Text("Make it once with serial TEMPLATE and caliber 00.").foregroundStyle(.secondary)
        }
        SwiftUI.Section("Trust") {
            TextField("Trust name", text: form.binding("trust.name"))
            Text("Exactly as on the trust document").font(.caption).foregroundStyle(.secondary)
            TextField("Your title", text: form.binding("responsible_persons.0.title"))
        }
    }

    private var individualSection: some View {
        SwiftUI.Section("Questions 11.A–11.M.1") {
            ForEach(form.options.questions) { question in
                VStack(alignment: .leading, spacing: 8) {
                    Text("\(question.id)  \(question.text)")
                    SettingsAnswerPicker(answer: Binding(get: {
                        form.settings.value(at: ["individual", "answers", question.id])?.string ?? ""
                    }, set: { form.settings.set(.string($0), at: ["individual", "answers", question.id]); form.saved = false }),
                        label: question.id).frame(width: 180)
                }
            }
            if form.options.questions.contains(where: { form.settings.value(at: ["individual", "answers", $0.id])?.string == "Yes" }) {
                Text("This helper only files when every answer is No").foregroundStyle(.red)
            }
            TextField("UPIN (optional)", text: form.binding("individual.upin"))
        }
    }

    private var cleoSection: some View {
        SwiftUI.Section("CLEO") {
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
    private var firearmSection: some View {
        SwiftUI.Section("Firearm") {
            TextField("Model", text: form.binding("firearm.model"))
            TextField("Default overall length (inches)", text: form.binding("firearm.overall_length"))
            LabeledContent("Description") { TextEditor(text: form.binding("firearm.description")).frame(height: 80).border(.quaternary) }
            Text("\(form.text("firearm.description").count) / \(form.options.description_max) characters")
                .foregroundStyle(form.text("firearm.description").count > form.options.description_max ? Color.red : Color.secondary)
        }
    }
    private var filesSection: some View {
        SwiftUI.Section("Files") {
            SettingsFileRow(title: "Fingerprint .eft", path: form.binding("files.eft"), extensions: ["eft"], workspace: model.workspace)
            SettingsFileRow(title: "Photo", path: form.binding("files.photo"), extensions: ["jpg", "jpeg", "png"], workspace: model.workspace)
            if form.isTrust {
                SettingsFileRow(title: "Trust document PDF", path: form.binding("files.trust_document"), extensions: ["pdf"], workspace: model.workspace)
                TextField("Trust document description", text: form.binding("files.trust_document_desc"))
            }
            ForEach(Array((form.settings.value(at: "docs")?.array ?? []).indices), id: \.self) { index in
                VStack(alignment: .leading) {
                    SettingsFileRow(title: "Supporting document", path: form.binding("docs.\(index).path"), workspace: model.workspace)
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
    private func flag(_ key: String, default on: Bool = true) -> Binding<Bool> {
        Binding(get: {
            if case .bool(let value) = form.settings.value(at: key) ?? .null { return value }
            return on
        }, set: { form.set(.bool($0), key) })
    }

    var optionsSection: some View {
        SwiftUI.Section("Options") {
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

    private var peopleSection: some View {
        SwiftUI.Section("Other responsible persons") {
            ForEach(Array((form.settings.value(at: "responsible_persons")?.array ?? []).indices.dropFirst()), id: \.self) { index in
                HStack {
                    Text("\(index + 1). \(form.text("responsible_persons.\(index).first_name")) \(form.text("responsible_persons.\(index).last_name"))")
                    Spacer()
                    Button("Edit") { personEdit = PersonEdit(index: index, value: form.settings.value(at: "responsible_persons.\(index)") ?? .object([:])) }
                    Button("Remove", role: .destructive) { removingPerson = index }
                }
            }
            Button("Add Responsible Person") {
                personEdit = PersonEdit(index: max(1, form.settings.value(at: "responsible_persons")?.array.count ?? 0), value: .object([:]))
            }
        }
    }
}

private struct SettingsPersonSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State var person: JSONValue
    @State var copy: String
    let options: SettingsOptions
    let onSave: (JSONValue, String) -> Void
    @State private var answers: [String: JSONValue] = [:]
    @State private var error: String?
    @State private var busy = false
    @State private var discard = false
    @State private var original: JSONValue?
    @State private var originalCopy = ""
    private var dirty: Bool { original != nil && (person != original || copy != originalCopy) }
    func text(_ path: String) -> Binding<String> {
        Binding(get: { person.value(at: path)?.string ?? "" }, set: { person.set(.string($0), at: path) })
    }
    var body: some View {
        VStack(alignment: .leading) {
            Text("Responsible person").font(.title2.bold()).padding()
            Form {
                SettingsPersonFields(person: $person, options: options, full: true)
                SettingsFileRow(title: "Fingerprint .eft", path: text("eft"), extensions: ["eft"], workspace: model.workspace)
                SettingsFileRow(title: "Photo", path: text("photo"), extensions: ["jpg", "jpeg", "png"], workspace: model.workspace)
                SettingsFileRow(title: "Their signed 5320.23 PDF", path: $copy, extensions: ["pdf"], workspace: model.workspace, chosen: { path in
                    Task {
                        busy = true; answers = [:]
                        defer { busy = false }
                        do { answers = try await SettingsForm.answers(path, person: true, model: model); error = nil }
                        catch { self.error = error.localizedDescription }
                    }
                })
                if copy.isEmpty, let name = person.value(at: "template")?.string, !name.isEmpty { Text("Saved template: \(name)").foregroundStyle(.secondary) }
                if !answers.isEmpty {
                    Button("Fill in \(answers.count) answers read from it") {
                        for (path, value) in answers { person.set(value, at: path) }; answers = [:]
                    }
                }
                if let error { Text(error).foregroundStyle(.red) }
            }.formStyle(.grouped)
            HStack {
                Button("Cancel") { if dirty { discard = true } else { dismiss() } }.keyboardShortcut(.cancelAction)
                Spacer()
                if busy { ProgressView().controlSize(.small) }
                Button("Done") { onSave(person, copy); dismiss() }.buttonStyle(.borderedProminent)
            }.padding()
        }.frame(width: 640, height: 720).disabled(busy)
        .onAppear { original = person; originalCopy = copy }
        .interactiveDismissDisabled(dirty || busy)
        .background(SettingsCloseGuard(needsWarning: dirty || busy))
        .alert("Discard this person's changes?", isPresented: $discard) {
            Button("Keep Editing", role: .cancel) {}
            Button("Discard Changes", role: .destructive) { dismiss() }
        }
    }
}

/// Protect window closure as well as sheet dismissal. Preserve the host window's existing delegate.
private struct SettingsCloseGuard: NSViewRepresentable {
    var needsWarning: Bool
    func makeCoordinator() -> Coordinator { Coordinator() }
    func makeNSView(context: Context) -> NSView { NSView() }
    func updateNSView(_ view: NSView, context: Context) {
        context.coordinator.needsWarning = needsWarning
        DispatchQueue.main.async { context.coordinator.attach(view.window) }
    }
    static func dismantleNSView(_ view: NSView, coordinator: Coordinator) { coordinator.detach() }
    final class Coordinator: NSObject, NSWindowDelegate {
        var needsWarning = false
        weak var window: NSWindow?
        weak var previous: NSWindowDelegate?
        func attach(_ window: NSWindow?) {
            guard let window, self.window !== window else { return }
            detach(); self.window = window; previous = window.delegate; window.delegate = self
        }
        func detach() {
            if let window, window.delegate === self { window.delegate = previous }
            window = nil
        }
        override func responds(to selector: Selector!) -> Bool {
            super.responds(to: selector) || (previous?.responds(to: selector) ?? false)
        }
        override func forwardingTarget(for selector: Selector!) -> Any? { previous }
        func windowShouldClose(_ sender: NSWindow) -> Bool {
            if needsWarning {
                let alert = NSAlert()
                alert.messageText = "Discard unsaved settings?"
                alert.informativeText = "Your changes have not been saved."
                alert.addButton(withTitle: "Keep Editing")
                alert.addButton(withTitle: "Discard Changes")
                guard alert.runModal() == .alertSecondButtonReturn else { return false }
            }
            return previous?.windowShouldClose?(sender) ?? true
        }
    }
}


private struct CleoPerson: Decodable, Identifiable {
    let person: Int
    let who: String
    let set: Bool
    var id: Int { person }
}
private struct CleoPeople: Decodable { let people: [CleoPerson] }
private struct CleoSaved: Decodable { let warning: String }

/// Settings > CLEO copies: the CLEO copy of each responsible person's signed 5320.23 (optional). Saved right away,
/// as in the menu (the engine test-stamps it and keeps the old one if the new one doesn't stamp).
struct CleoCopiesSection: View {
    @EnvironmentObject var model: AppModel
    @State private var people: [CleoPerson] = []
    @State private var message: String?
    @State private var error: String?

    var body: some View {
        SwiftUI.Section("CLEO copies of the 5320.23 (optional)") {
            Text("The generator makes a CLEO copy along with the ATF copy. With it, each batch ends with one PDF to mail to your CLEO (no serials on it). Saved right away.")
                .font(.caption).foregroundStyle(.secondary)
            ForEach(people) { p in
                HStack {
                    Text(p.who)
                    Spacer()
                    Text(p.set ? "Set" : "Not set").foregroundStyle(p.set ? .green : .secondary)
                    Button(p.set ? "Replace…" : "Choose…") { choose(p.person) }
                    if p.set { Button("Remove", role: .destructive) { Task { await call("cleo_copy_remove", ["person": p.person]) } } }
                }
            }
            if let message { Text(message).font(.caption).foregroundStyle(.orange) }
            if let error { Text(error).font(.caption).foregroundStyle(.red) }
        }
        .task { await reload() }
    }

    private func choose(_ person: Int) {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.pdf]
        panel.message = "The CLEO copy of the same signed 5320.23 (its footer says \"CLEO Copy\")"
        guard panel.runModal() == .OK, let url = panel.url else { return }
        Task {
            error = nil; message = nil
            do {
                let r = try await model.engine("cleo_copy_set", ["person": person, "path": url.path], as: CleoSaved.self)
                message = r.warning.isEmpty ? nil : r.warning
            } catch { self.error = error.localizedDescription }
            await reload()
        }
    }

    private func call(_ method: String, _ params: [String: Any]) async {
        error = nil; message = nil
        do { _ = try await model.engine(method, params, as: Ignored.self) } catch { self.error = error.localizedDescription }
        await reload()
    }

    private func reload() async {
        people = (try? await model.engine("cleo_copies", as: CleoPeople.self))?.people ?? []
    }
}
