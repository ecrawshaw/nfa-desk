import AppKit
import SwiftUI

struct SettingsView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @StateObject private var form = SettingsForm()
    @State private var discard = false
    @State private var pendingClose = false
    @State private var pendingSection: Section?
    @State private var currentSection: Section?
    @State private var personEdit: PersonEdit?
    @State private var builderFor: TemplateBuilderTarget?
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
                Button("Open data folder") { model.openDataFolder() }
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
        .sheet(item: $builderFor) { target in
            TemplateBuilderSheet(person: target.id, known: TemplateBuilderSheet.known(form, person: target.id)) { built in
                form.pendingCleo[target.id] = built.cleo
                Task { await form.readTemplate(built.atf, model: model); form.fillTemplate() }
            }.environmentObject(model)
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
            Button("Make a new 5320.23 template…") { builderFor = TemplateBuilderTarget(id: 0) }
            Text("Made here or chosen: one signed template with serial TEMPLATE and caliber 00. Save settings to use it.").foregroundStyle(.secondary)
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
            SettingsCleoFields(form: form)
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
            SettingsSupportingDocumentsFields(form: form, workspace: model.workspace)
        }
    }
    var optionsSection: some View {
        SwiftUI.Section("Options") {
            SettingsOptionsFields(form: form)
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
