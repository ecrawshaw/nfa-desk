import AppKit
import SwiftUI

struct SetupBanner: View {
    @EnvironmentObject var model: AppModel
    var body: some View {
        if let title = model.setupBanner {
            HStack(spacing: 12) {
                Image(systemName: "info.circle").foregroundStyle(Color.accentColor)
                Text(title).fontWeight(.medium)
                Text("Your progress is saved on this Mac.").foregroundStyle(.secondary)
                Spacer()
                Button(model.snapshot.configured && model.setupChecks.contains { $0.level != "ok" } ? "Fix" : "Continue setup") {
                    let issue = model.setupChecks.first { $0.level != "ok" }
                    let step = issue.map { SetupStep.fixing($0.label + " " + $0.detail) }
                    model.openSetup(at: step)
                }.disabled(model.running || model.activeRun != nil)
            }.font(.callout).padding(.horizontal, 20).padding(.vertical, 10)
                .background(Color.accentColor.opacity(0.07))
        }
    }
}

struct SetupWizardView: View {
    let workspace: URL?
    @EnvironmentObject var model: AppModel
    @StateObject private var form = SettingsForm()
    @State private var working = false
    @State private var validationTask: Task<Void, Never>?
    @State private var attempted: Set<SetupStep> = []
    @State private var selectedPerson = 0
    @State private var cleoRead = false
    @State private var templateNote: String?
    @State private var builderFor: TemplateBuilderTarget?
    @State private var localError: String?
    @State private var lastCheckPassed = false
    @State private var skippedPractice = false
    private var step: SetupStep { model.setupDraft.resumeStep }
    private var locked: Bool { working || form.busy || model.running }
    private var people: [JSONValue] {
        let all = form.settings.value(at: "responsible_persons")?.array ?? []
        return form.isTrust ? all : Array(all.prefix(1))
    }
    private var personIndex: Int { min(selectedPerson, max(0, people.count - 1)) }
    private var visibleSteps: [SetupStep] { SetupStep.steps(individual: form.loaded && !form.isTrust) }
    private var stepErrors: [String] {
        form.validation.errors.filter { target($0) == step }
    }
    private var eligibilityPaths: [String] {
        form.isTrust ? people.indices.map { "responsible_persons.\($0).answers" } : ["individual.answers"]
    }
    private var nextUnansweredPerson: Int? {
        guard step == .eligibility, form.isTrust, people.count > 1, !eligibilityYes,
              !form.options.questions.isEmpty else { return nil }
        func needsAnswers(_ index: Int) -> Bool {
            form.options.questions.contains { answer(eligibilityPaths[index], $0.id).isEmpty }
        }
        guard !needsAnswers(personIndex) else { return nil }
        return (1..<people.count).map { (personIndex + $0) % people.count }.first(where: needsAnswers)
    }
    private var eligibilityComplete: Bool {
        !form.options.questions.isEmpty && eligibilityPaths.allSatisfy { path in
            form.options.questions.allSatisfy { answer(path, $0.id) == "No" }
        }
    }
    private var eligibilityYes: Bool {
        eligibilityPaths.contains { path in form.options.questions.contains { answer(path, $0.id) == "Yes" } }
    }
    private func answer(_ path: String, _ question: String) -> String {
        form.settings.value(at: path.split(separator: ".").map(String.init) + [question])?.string ?? ""
    }
    private func target(_ error: String) -> SetupStep {
        let step = SetupStep.fixing(error)
        return step == .otherPeople && !form.isTrust ? .you : step
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Label("NFA Desk", systemImage: "rectangle.split.3x1").fontWeight(.semibold)
                Text("Set up your workspace").foregroundStyle(.secondary)
                Spacer()
                Text("Progress saves as you go").font(.caption).foregroundStyle(.secondary)
                Button("Finish later") { stash(); model.deferSetup() }.disabled(locked)
            }.padding(.horizontal, 26).padding(.vertical, 16)
            Divider()
            HStack(spacing: 0) {
                rail.frame(width: 228)
                Divider()
                VStack(alignment: .leading, spacing: 0) {
                    VStack(alignment: .leading, spacing: 8) {
                        Text("STEP \(step.rawValue) OF 12").font(.system(size: 10, weight: .semibold)).tracking(1.3).foregroundStyle(.secondary)
                        Text(step.title).font(.system(size: 28, weight: .semibold))
                        Text(subtitle).font(.callout).foregroundStyle(.secondary)
                    }.padding(.horizontal, 32).padding(.top, 28).padding(.bottom, 18)
                    if let error = model.setupDraftError ?? localError ?? form.error ?? model.error {
                        Text(error).font(.callout).foregroundStyle(.red).textSelection(.enabled).padding(.horizontal, 32).padding(.bottom, 10)
                    }
                    if step.rawValue >= 3 && !form.loaded {
                        VStack(spacing: 12) {
                            if form.busy { ProgressView("Reading helper settings…") }
                            else { Button("Read settings again") { Task { await prepareForm() } } }
                        }.frame(maxWidth: .infinity, maxHeight: .infinity)
                    } else {
                        content
                            .disabled(working || form.busy)
                            .frame(maxWidth: .infinity, maxHeight: .infinity)
                    }
                    if attempted.contains(step) && !stepErrors.isEmpty {
                        VStack(alignment: .leading, spacing: 5) {
                            ForEach(stepErrors, id: \.self) { Text($0).foregroundStyle(.red).font(.callout) }
                        }.padding(.horizontal, 32).padding(.vertical, 10)
                    }
                    Divider()
                    footer.padding(.horizontal, 32).padding(.vertical, 18)
                }
            }
        }
        .background(Color(nsColor: .windowBackgroundColor))
        .task { if model.ready { await prepareForm() } }
        .sheet(item: $builderFor) { target in
            TemplateBuilderSheet(person: target.id, known: TemplateBuilderSheet.known(form, person: target.id)) { built in
                form.pendingCleo[target.id] = built.cleo
                Task { await readTemplate(built.atf, index: target.id) }
            }.environmentObject(model)
        }
        .onChange(of: model.running) { _, running in
            if !running && model.ready && !form.loaded { Task { await prepareForm() } }
        }
        .onChange(of: model.setupDraft.step) { _, next in
            if next == .check { Task { await checkSetup() } }
        }
        .onDisappear { stash(); form.draftChanged = nil; validationTask?.cancel() }
    }

    private var rail: some View {
        VStack(alignment: .leading, spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 3) {
                    ForEach(visibleSteps) { item in
                        if item == visibleSteps.first || item.group != item.previous(individual: form.loaded && !form.isTrust)?.group {
                            Text(item.group).font(.system(size: 9, weight: .semibold)).tracking(0.8)
                                .foregroundStyle(.secondary).padding(.top, 18).padding(.bottom, 7).padding(.horizontal, 12)
                        }
                        Button { navigate(item) } label: {
                            HStack(spacing: 10) {
                                ZStack {
                                    Circle().fill(item == step ? Color.accentColor : Color.secondary.opacity(0.10))
                                    if model.setupDraft.done.contains(item) {
                                        Image(systemName: "checkmark").font(.system(size: 9, weight: .semibold))
                                    } else { Text("\(item.rawValue)").font(.system(size: 10)) }
                                }.foregroundStyle(item == step ? Color.white : Color.secondary).frame(width: 21, height: 21)
                                Text(item.title).font(.system(size: 12, weight: item == step ? .semibold : .regular))
                                Spacer(minLength: 0)
                            }.padding(.horizontal, 10).padding(.vertical, 7).contentShape(Rectangle())
                                .foregroundStyle(item == step ? Color.accentColor : Color.primary)
                                .background(item == step ? Color.accentColor.opacity(0.12) : .clear, in: RoundedRectangle(cornerRadius: 7))
                        }.buttonStyle(.plain).disabled(locked || !canVisit(item))
                    }
                }.padding(.horizontal, 12).padding(.top, 4)
            }
            VStack(alignment: .leading, spacing: 7) {
                ProgressView(value: Double(model.setupDraft.completedCount), total: 12)
                Text("\(model.setupDraft.completedCount) of 12 complete").font(.caption).foregroundStyle(.secondary)
                Label("Stored on this Mac", systemImage: "lock").font(.caption).foregroundStyle(.secondary)
            }.padding(22)
        }.background(Color(nsColor: .controlBackgroundColor).opacity(0.65))
    }

    private var subtitle: String {
        switch step {
        case .helper: model.managedFolder == nil ? "Connect the folder that fills your forms in eForms." : "NFA Desk includes the eforms-form1 helper."
        case .install: "A private Python environment and browser for your helper."
        case .disclaimer: "Please read this before preparing an application."
        case .whoFiles: "File for your trust or in your own name."
        case .you: "Your details, just as they appear on your documents."
        case .otherPeople: "Include every other responsible person in your trust."
        case .documents: "Choose the files once. The helper checks them locally."
        case .eligibility: form.isTrust && people.count > 1
            ? "Person \(personIndex + 1) of \(people.count) · \(personName(personIndex)). Review the questions for each person."
            : "Read every question and choose Yes or No."
        case .cleo: "Review your notification recipient. Nothing is sent here."
        case .options: "Choose your backup and update preferences."
        case .check: "A final check before your first practice run."
        case .practice: "See how the filing flow works. Practice never submits."
        }
    }

    @ViewBuilder private var content: some View {
        switch step {
        case .helper: helperContent
        case .install: SetupInstallView(installer: model.setupInstaller)
        case .disclaimer:
            Form {
                SwiftUI.Section("Please read and understand") {
                    Text(form.options.disclaimer).textSelection(.enabled)
                    Toggle("I understand and accept", isOn: $form.accepted).disabled(form.exists)
                    if form.exists { Label("Already accepted for this workspace", systemImage: "checkmark.circle").foregroundStyle(.secondary) }
                }
                SwiftUI.Section { privacyNote }
            }.formStyle(.grouped)
        case .whoFiles:
            Form {
                SwiftUI.Section("Applicant") {
                    Picker("Who files", selection: form.binding("applicant_type")) {
                        Text("Trust").tag("trust"); Text("Individual").tag("individual")
                    }.pickerStyle(.segmented)
                }
                if form.isTrust {
                    SwiftUI.Section("Your trust") {
                        templatePrefillButton
                        TextField("Trust name", text: form.binding("trust.name"))
                        Text("Exactly as on the trust document. Your template can fill this in.").foregroundStyle(.secondary)
                        SettingsFileRow(title: "Trust document PDF", path: form.binding("files.trust_document"), extensions: ["pdf"], workspace: model.workspace)
                        TextField("Trust document description", text: form.binding("files.trust_document_desc"))
                    }
                } else { SwiftUI.Section { Text("Your name and contact details also come from your eForms account when you sign in.") } }
            }.formStyle(.grouped)
        case .you:
            Form {
                SwiftUI.Section("You · person filing") {
                    templatePrefillButton
                    SettingsPersonFields(person: personBinding(0), options: form.options, full: true).id(form.revision)
                    TextField("UPIN (optional)", text: form.binding("individual.upin"))
                    Text("Review details read from your 5320.23 and fill in anything missing.").foregroundStyle(.secondary)
                }
            }.formStyle(.grouped)
        case .otherPeople: otherPeopleContent
        case .documents: documentsContent
        case .eligibility: eligibilityContent
        case .cleo:
            Form {
                SwiftUI.Section {
                    if cleoRead { Label("Read from your 5320.23 · edit if needed", systemImage: "doc.text").foregroundStyle(.secondary) }
                    else { Text("No CLEO details were read from your template. Type the recipient below.").foregroundStyle(.secondary) }
                    SettingsCleoFields(form: form)
                }
                SwiftUI.Section { Text("Preparing a CLEO copy does not send it. You arrange delivery yourself.").foregroundStyle(.secondary) }
            }.formStyle(.grouped)
        case .options:
            Form {
                SwiftUI.Section("Storage & updates") { SettingsOptionsFields(form: form) }
                if form.validation.errors.contains(where: { target($0) == .options }) {
                    SwiftUI.Section("Defaults need attention") {
                        Text("Restore the helper’s defaults to continue. You can edit the model, description and overall length in Settings after setup.").foregroundStyle(.secondary)
                        Button("Restore helper defaults") {
                            form.set(.string("N/A"), "firearm.model")
                            form.set(.string("12"), "firearm.overall_length")
                            form.set(.string(form.options.default_description), "firearm.description")
                        }
                    }
                }
            }.formStyle(.grouped)
        case .check: checkContent
        case .practice: practiceContent
        }
    }

    private var templatePrefillButton: some View {
        Button("Fill from your 5320.23…") {
            if let path = chooseSettingsFile(["pdf"]) { Task { await readTemplate(path, index: 0) } }
        }
    }

    private var helperContent: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                Image(systemName: "folder").font(.system(size: 36, weight: .light)).foregroundStyle(Color.accentColor).padding(.top, 14)
                if model.managedFolder == nil {
                    GroupBox {
                        VStack(alignment: .leading, spacing: 18) {
                            Text("Get the eforms-form1 folder").font(.headline)
                            Text("Download the helper, extract the folder, then choose it here. Already have it? Choose its current location.").foregroundStyle(.secondary)
                            HStack {
                                Link("Download eforms-form1", destination: AppModel.helperDownloadURL).buttonStyle(.borderedProminent)
                                Button("Choose eforms-form1 folder…") { model.chooseWorkspace() }
                            }
                            Text("NFA Desk needs the helper’s preset support. For now, use the presets branch of ecrawshaw/eforms-form1.").font(.callout).foregroundStyle(.secondary)
                        }.padding(16).frame(maxWidth: .infinity, alignment: .leading)
                    }
                }
                if let workspace = model.workspace {
                    Label(workspace.path, systemImage: "checkmark.circle.fill").foregroundStyle(.green).textSelection(.enabled)
                }
                if model.managedFolder != nil {
                    HStack {
                        Button("Use my existing eforms-form1 folder…") { model.chooseWorkspace() }
                        if model.usingOtherHelper { Button("Use built-in helper") { model.useBuiltInHelper() } }
                    }.disabled(model.running || model.activeRun != nil)
                }
                privacyNote
            }.padding(.horizontal, 32).padding(.bottom, 24)
        }
    }

    private var otherPeopleContent: some View {
        Form {
            SwiftUI.Section {
                Text("Your details are in You. Each other person needs their own signed 5320.23, photo and fingerprint file.").foregroundStyle(.secondary)
                ForEach(Array(people.indices.dropFirst()), id: \.self) { index in
                    DisclosureGroup(personName(index)) {
                        SettingsPersonFields(person: personBinding(index), options: form.options, full: true)
                        Button("Remove person", role: .destructive) { form.removePerson(index) }
                    }
                }
                Button("Add responsible person") {
                    var list = people
                    list.append(.object([:]))
                    form.set(.array(list), "responsible_persons")
                }
            }
        }.formStyle(.grouped)
    }

    private var documentsContent: some View {
        Form {
            SwiftUI.Section {
                if form.isTrust || !form.newTemplate.isEmpty {
                    personPicker
                }
                Text("Each person needs one signed 5320.23 template (serial TEMPLATE, caliber 00). Make it here, or choose one you already have. Each person uses the CLEO where they live.").foregroundStyle(.secondary)
                Button("Make a 5320.23 template for \(personName(personIndex))…") { builderFor = TemplateBuilderTarget(id: personIndex) }
                    .buttonStyle(.borderedProminent)
            }
            SwiftUI.Section(personName(personIndex)) {
                if form.isTrust || personIndex == 0 {
                    templateRow(personIndex)
                }
                documentRow("Passport-style photo", key: personIndex == 0 ? "files.photo" : "responsible_persons.\(personIndex).photo", extensions: ["jpg", "jpeg", "png"])
                documentRow("Fingerprint card (.eft)", key: personIndex == 0 ? "files.eft" : "responsible_persons.\(personIndex).eft", extensions: ["eft"])
            }
            if form.isTrust {
                SwiftUI.Section("Trust document") {
                    documentRow("Trust document PDF", key: "files.trust_document", extensions: ["pdf"])
                }
            }
            SwiftUI.Section("Supporting documents · optional") {
                SettingsSupportingDocumentsFields(form: form, workspace: model.workspace)
            }
            if let templateNote { SwiftUI.Section { Text(templateNote).foregroundStyle(.secondary) } }
        }.formStyle(.grouped)
    }

    private var personPicker: some View {
        Picker("Person", selection: $selectedPerson) {
            ForEach(Array(people.indices), id: \.self) { Text(personName($0)).tag($0) }
        }.pickerStyle(.segmented)
    }
    private func personName(_ index: Int) -> String {
        if index == 0 { return "You" }
        let name = [form.text("responsible_persons.\(index).first_name"), form.text("responsible_persons.\(index).last_name")].filter { !$0.isEmpty }.joined(separator: " ")
        return name.isEmpty ? "Responsible person \(index + 1)" : name
    }
    private func personBinding(_ index: Int) -> Binding<JSONValue> {
        Binding(get: { form.settings.value(at: "responsible_persons.\(index)") ?? .object([:]) },
                set: { form.set($0, "responsible_persons.\(index)") })
    }
    private func documentRow(_ title: String, key: String, extensions: [String]) -> some View {
        VStack(alignment: .leading, spacing: 7) {
            SettingsFileRow(title: title, path: form.binding(key), extensions: extensions, workspace: model.workspace)
            documentStatus(key)
        }
    }
    @ViewBuilder private func documentStatus(_ key: String) -> some View {
        if let status = form.validation.documents.first(where: { $0.key == key }) {
            Label(status.level == "ok" ? "Valid · \(status.detail)" : "\(status.level == "missing" ? "Missing" : status.level == "warn" ? "Check" : "Problem") · \(status.detail)",
                  systemImage: status.level == "ok" ? "checkmark.circle.fill" : "exclamationmark.circle")
                .font(.caption).foregroundStyle(status.level == "ok" ? Color.green : Color.orange)
        } else { Text("Choose a file to check it").font(.caption).foregroundStyle(.secondary) }
    }
    private func templateRow(_ index: Int) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text(index == 0 && !form.isTrust ? "5320.23 template · optional for an individual" : "Signed 5320.23 template PDF")
                Spacer()
                Button("Choose PDF…") {
                    if let path = chooseSettingsFile(["pdf"]) { Task { await readTemplate(path, index: index) } }
                }
                if let path = templatePath(index), !path.isEmpty {
                    Button("Read again") { Task { await readTemplate(path, index: index, replacing: false) } }
                }
            }
            if let path = templatePath(index) { Text(path).font(.caption).foregroundStyle(.secondary).textSelection(.enabled) }
            if form.isTrust { documentStatus("template.\(index)") }
        }
    }
    private func templatePath(_ index: Int) -> String? {
        if index == 0 {
            if !form.newTemplate.isEmpty { return form.newTemplate }
            return form.templateExists ? model.workspace?.appendingPathComponent("forms/5320.23.pdf").path : nil
        }
        if let path = form.copies[String(index + 1)], !path.isEmpty { return path }
        let name = form.text("responsible_persons.\(index).template")
        return name.isEmpty ? nil : model.workspace?.appendingPathComponent("forms/\(name)").path
    }

    private var eligibilityContent: some View {
        Form {
            if form.isTrust { SwiftUI.Section { personPicker; Text("Review these alongside each person’s signed 5320.23. Their template remains the filing document.").foregroundStyle(.secondary) } }
            SwiftUI.Section("Questions 11.A–11.M.1") {
                let path = form.isTrust ? "responsible_persons.\(personIndex).answers" : "individual.answers"
                ForEach(form.options.questions) { question in
                    HStack(alignment: .top, spacing: 18) {
                        Text("\(question.id)  \(question.text)").frame(maxWidth: .infinity, alignment: .leading)
                        SettingsAnswerPicker(answer: Binding(get: { answer(path, question.id) }, set: {
                            form.settings.set(.string($0), at: path.split(separator: ".").map(String.init) + [question.id])
                        }), label: question.id).frame(width: 100)
                    }.padding(.vertical, 5)
                }
            }
            SwiftUI.Section {
                if eligibilityYes {
                    Label("Stop here. This helper only files when every answer is No. Review the full question in eForms.", systemImage: "hand.raised.fill").foregroundStyle(.red)
                } else if let next = nextUnansweredPerson {
                    Text("Review the eligibility questions for \(personName(next)) next.")
                } else if eligibilityComplete {
                    Label("Eligibility review complete", systemImage: "checkmark.circle")
                } else {
                    Text("Answer each question for the selected person.").foregroundStyle(.secondary)
                }
            }
        }.formStyle(.grouped).id(personIndex)
    }

    private var checkContent: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                HStack {
                    Text(form.exists && form.validation.errors.isEmpty ? "Settings saved" : "Review the items below").font(.headline)
                    Spacer()
                    Button("Check again") { Task { await checkSetup() } }.disabled(locked)
                }
                ForEach(Array(form.validation.errors.enumerated()), id: \.offset) { _, error in
                    checkRow(label: error, detail: "", okay: false, step: target(error))
                }
                if !eligibilityComplete { checkRow(label: "Eligibility", detail: eligibilityYes ? "An answer is Yes. Stop here." : "Answer every question for each person.", okay: false, step: .eligibility) }
                ForEach(Array(model.setupChecks.enumerated()), id: \.offset) { _, check in
                    if check.label != "Settings" || form.exists {
                        checkRow(label: check.label, detail: check.detail, okay: check.level == "ok", step: target(check.label + " " + check.detail))
                    }
                }
                if !form.problems.isEmpty {
                    ForEach(form.problems, id: \.self) { problem in checkRow(label: problem, detail: "", okay: false, step: target(problem)) }
                }
            }.padding(.horizontal, 32).padding(.bottom, 24)
        }
    }
    private func checkRow(label: String, detail: String, okay: Bool, step destination: SetupStep) -> some View {
        HStack(alignment: .top, spacing: 12) {
            Image(systemName: okay ? "checkmark.circle.fill" : "exclamationmark.circle.fill").foregroundStyle(okay ? .green : .orange)
            VStack(alignment: .leading, spacing: 4) {
                Text(label).fontWeight(.medium)
                if !detail.isEmpty { Text(detail).font(.callout).foregroundStyle(.secondary).textSelection(.enabled) }
            }
            Spacer()
            if !okay { Button("Fix") { navigate(destination) } }
        }.padding(14).background(Color(nsColor: .controlBackgroundColor), in: RoundedRectangle(cornerRadius: 8))
    }
    private var practiceContent: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                Image(systemName: "play.rectangle").font(.system(size: 38, weight: .light)).foregroundStyle(Color.accentColor)
                GroupBox {
                    VStack(alignment: .leading, spacing: 18) {
                        Text("Meet your filing flow.").font(.title2.weight(.semibold))
                        Text("Add one queued item with serial TEST-001, then open a practice run. The helper fills eForms and stops before signing and submission.").foregroundStyle(.secondary)
                        LabeledContent("Serial", value: "TEST-001")
                        LabeledContent("Submission", value: "Disabled for practice")
                        Text("You can remove the test item from your inventory afterwards.").font(.callout).foregroundStyle(.secondary)
                        HStack {
                            Button("Add a test item TEST-001 and practice") { Task { await practice() } }.buttonStyle(.borderedProminent).disabled(locked || !form.exists || !eligibilityComplete)
                            Button("Skip") { skippedPractice = true; model.setupDraft.done.insert(.practice); stash() }
                        }
                        if skippedPractice { Text("Practice skipped. You can try it later from your inventory.").foregroundStyle(.secondary) }
                    }.padding(18).frame(maxWidth: .infinity, alignment: .leading)
                }
                privacyNote
            }.padding(.horizontal, 32).padding(.bottom, 24)
        }
    }
    private var privacyNote: some View {
        Label("Your login, emailed code, signing PIN and SSN stay in your browser. NFA Desk never asks for or stores them.", systemImage: "lock")
            .font(.callout).foregroundStyle(.secondary)
    }
    private var footer: some View {
        HStack {
            if let previous = step.previous(individual: form.loaded && !form.isTrust) {
                Button("Back") { navigate(previous) }.disabled(locked)
            }
            Spacer()
            if locked { ProgressView().controlSize(.small) }
            Button(nextUnansweredPerson.map { "Next person: " + personName($0) } ?? (step == .practice ? "Go to your inventory" : "Continue")) {
                if let next = nextUnansweredPerson {
                    selectedPerson = next
                    localError = nil
                    attempted.remove(.eligibility)
                } else {
                    Task { await advance() }
                }
            }
                .buttonStyle(.borderedProminent).keyboardShortcut(.defaultAction)
                .disabled(locked || (step.rawValue >= 3 && !form.loaded) || (step == .helper && model.workspace == nil) || (step == .install && (!model.ready || model.setupInstaller.exitCode.map { $0 != 0 } == true)))
        }
    }

    private func canVisit(_ destination: SetupStep) -> Bool {
        if destination == .helper { return true }
        if model.workspace == nil { return false }
        if destination == .install { return true }
        if !model.ready || !form.loaded { return false }
        if destination.rawValue > 3 && !form.exists && !form.accepted { return false }
        // Practice always follows a successful check; earlier fields remain freely reviewable.
        return destination != .practice || model.setupDraft.done.contains(.check)
    }
    private func navigate(_ destination: SetupStep) {
        guard canVisit(destination), !locked else { return }
        model.setupDraft.step = destination
        localError = nil; form.error = nil
        stash()
    }
    private func stash() {
        guard model.workspace == workspace else { return }
        if form.loaded {
            model.setupDraft.settings = form.settings
            model.setupDraft.newTemplate = form.newTemplate
            model.setupDraft.copies = form.copies
            model.setupDraft.accepted = form.accepted
            model.setupDraft.cleoRead = cleoRead
        }
        model.persistSetupDraft()
    }
    private func prepareForm() async {
        guard !form.loaded else { return }
        await form.load(model)
        guard form.loaded else { return }
        if let settings = model.setupDraft.settings {
            form.settings = settings; form.newTemplate = model.setupDraft.newTemplate
            form.copies = model.setupDraft.copies; form.accepted = model.setupDraft.accepted
        }
        cleoRead = model.setupDraft.cleoRead
        if form.settings.value(at: "responsible_persons")?.array.isEmpty != false { form.set(.array([.object([:])]), "responsible_persons") }
        if form.exists { form.accepted = true }
        form.draftChanged = {
            guard model.workspace == workspace else { return }
            model.setupDraft.done.remove(step)
            model.setupDraft.done.remove(.check); model.setupDraft.done.remove(.practice)
            model.setupDraft.finished = false
            stash()
            validationTask?.cancel()
            validationTask = Task {
                try? await Task.sleep(for: .milliseconds(300))
                if !Task.isCancelled { await form.validate(model) }
            }
        }
        // Existing templates fill gaps; explicitly choosing a new template replaces the read fields.
        if model.setupDraft.settings == nil {
            for index in people.indices {
                if let path = templatePath(index) { await readTemplate(path, index: index, replacing: false) }
            }
        }
        stash()
        await form.validate(model)
        if step == .check { await checkSetup() }
    }
    private func readTemplate(_ path: String, index: Int, replacing: Bool = true) async {
        form.busy = true
        defer { form.busy = false }
        do {
            if replacing {
                if index == 0 { form.newTemplate = path }
                else { form.copies[String(index + 1)] = path }
            }
            let values = try await SettingsForm.answers(path, person: index != 0, model: model)
            form.applyTemplate(values, person: index, replacing: replacing)
            if index == 0 && values.keys.contains(where: { $0.hasPrefix("cleo.") }) { cleoRead = true }
            templateNote = values.isEmpty ? "No answers could be read from this PDF. Type your details and CLEO recipient in their steps." : "Read \(values.count) answers from the 5320.23 · review and edit if needed."
            form.revision = UUID(); form.error = nil
            stash(); await form.validate(model)
        } catch { form.error = error.localizedDescription }
    }
    private func checkSetup() async {
        guard !working, form.loaded else { return }
        working = true
        defer { working = false }
        if await form.validate(model) && (form.exists || form.accepted) { await form.save(model) }
        lastCheckPassed = await model.refreshSetupChecks(force: true)
        stash()
    }
    private func advance() async {
        attempted.insert(step); localError = nil
        if step == .install, let code = model.setupInstaller.exitCode, code != 0 {
            localError = "Retry the installation before continuing."; return
        }
        if step == .disclaimer && !form.exists && !form.accepted { localError = "Accept the disclaimer to continue."; return }
        if step.rawValue >= 4 && step.rawValue <= 10 {
            working = true
            let valid = await form.validate(model)
            if !stepErrors.isEmpty { working = false; return }
            if step == .documents && form.validation.documents.contains(where: { $0.level != "ok" && $0.level != "warn" }) {
                localError = "Resolve the document problems before continuing."; working = false; return
            }
            if step == .eligibility && !eligibilityComplete { localError = eligibilityYes ? "A Yes answer stops the helper." : "Answer each remaining question before continuing."; working = false; return }
            if valid && (form.exists || form.accepted) { await form.save(model); if !form.saved { working = false; return } }
            working = false
        }
        if step == .check {
            await checkSetup()
            guard lastCheckPassed, form.exists, form.saved, form.validation.errors.isEmpty, eligibilityComplete,
                  !model.setupChecks.isEmpty, !model.setupChecks.contains(where: { $0.level == "fail" }), form.problems.isEmpty else {
                localError = "Fix the items that block filing before continuing."; return
            }
        }
        model.setupDraft.done.insert(step)
        if step == .practice {
            model.setupDraft.done = Set(visibleSteps)
            model.setupDraft.finished = true
            stash()
            if model.setupDraftError == nil { model.showSetupWizard = false; model.section = .inventory }
        } else if let next = step.next(individual: form.loaded && !form.isTrust) {
            model.setupDraft.step = next; stash()
        }
    }
    private func practice() async {
        working = true; localError = nil
        defer { working = false }
        do {
            let existing = model.snapshot.items.first { $0.serial.uppercased() == "TEST-001" }
            if let existing, existing.pipelineStatus != "Queued" { throw EngineError(message: "TEST-001 is already in use. Remove or rename the test item before practising.") }
            if existing == nil {
                let defaults = try await model.engine("add_defaults", as: AddDefaults.self)
                _ = try await model.engine("add", ["serial": "TEST-001", "count": 1, "caliber": "22", "length": defaults.length], as: Ignored.self)
                await model.refreshInventory()
                guard model.snapshot.items.contains(where: { $0.serial.uppercased() == "TEST-001" }) else {
                    throw EngineError(message: "TEST-001 was added, but the inventory could not be refreshed. Refresh and try practice again.")
                }
                model.didWrite("Added TEST-001 for practice")
            }
            model.setupDraft.done.insert(.practice); stash()
            guard model.setupDraftError == nil else { return }
            model.jobPreselect = ["TEST-001"]
            model.browserJob = .practice
        } catch { localError = error.localizedDescription }
    }
}

private struct SetupInstallView: View {
    @EnvironmentObject var model: AppModel
    @ObservedObject var installer: SetupInstaller
    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                GroupBox {
                    VStack(alignment: .leading, spacing: 18) {
                        HStack {
                            Text(installer.running ? installer.phase.title : installer.exitCode == 0 ? "Your helper is ready" : installer.exitCode != nil ? "Installation needs attention" : model.ready ? "Dependencies are installed" : "Install dependencies").font(.headline)
                            Spacer()
                            if installer.running { ProgressView().controlSize(.small) }
                        }
                        if installer.running { ProgressView(value: Double(installer.phase.rawValue), total: 4) }
                        ForEach([InstallPhase.python, .dependencies, .browser], id: \.rawValue) { phase in
                            let done = installer.exitCode == 0 || installer.phase.rawValue > phase.rawValue
                            Label(phase.title, systemImage: done ? "checkmark.circle.fill" : "circle")
                                .foregroundStyle(done ? Color.green : Color.secondary)
                        }
                        if let code = installer.exitCode, code != 0 {
                            Text("The installer ended with exit code \(code). Review the details, then retry.").foregroundStyle(.red)
                        }
                        if !installer.running {
                            Button(installer.exitCode != nil && installer.exitCode != 0 ? "Retry" : model.ready ? "Repair installation" : "Install dependencies") { model.installForSetup() }
                                .buttonStyle(.borderedProminent).disabled(model.workspace == nil)
                        } else { Button("Stop installation", role: .destructive) { model.interrupt() } }
                        DisclosureGroup("Show details") {
                            ScrollView([.horizontal, .vertical]) {
                                Text(installer.log.isEmpty ? "Installer output appears here." : installer.log)
                                    .font(.system(size: 11, design: .monospaced)).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                            }.frame(height: 210)
                        }
                    }.padding(16).frame(maxWidth: .infinity, alignment: .leading)
                }
                Text("Everything is installed for this helper folder. This can take a few minutes.").font(.callout).foregroundStyle(.secondary)
            }.padding(.horizontal, 32).padding(.bottom, 24)
        }
    }
}
