import XCTest
@testable import NFADesk

final class SetupStateTests: XCTestCase {
    func testOrderAndIndividualSkip() {
        XCTAssertEqual(SetupStep.allCases.map(\.title), ["Helper", "Install", "Before you begin", "Who files", "You", "Other people", "Documents", "Eligibility", "CLEO", "Options", "Check setup", "Practice"])
        XCTAssertEqual(SetupStep.steps(individual: false).count, 12)
        XCTAssertEqual(SetupStep.steps(individual: true).count, 11)
        XCTAssertEqual(SetupStep.you.next(individual: true), .documents)
        XCTAssertEqual(SetupStep.documents.previous(individual: true), .you)
        XCTAssertLessThan(SetupStep.documents.rawValue, SetupStep.cleo.rawValue)
        XCTAssertNil(SetupStep.practice.next(individual: false))
    }
    func testDraftResumesAnswersFilesAcceptanceAndCompletedStepsPerWorkspace() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: dir) }
        let store = SetupDraftStore(directory: dir)
        let first = URL(fileURLWithPath: "/invented/helper-one")
        let second = URL(fileURLWithPath: "/invented/helper-two")
        var draft = SetupDraft()
        draft.step = .cleo; draft.done = [.helper, .install, .documents]
        draft.settings = .object(["trust": .object(["name": .string("Example Family Trust")])])
        draft.newTemplate = "/invented/template.pdf"; draft.copies = ["2": "/invented/person.pdf"]
        draft.accepted = true; draft.cleoRead = true
        try store.write(draft, workspace: first)
        XCTAssertEqual(try store.read(workspace: first), draft)
        XCTAssertNil(try store.read(workspace: second))
        XCTAssertNotEqual(store.url(workspace: first), store.url(workspace: nil))
        XCTAssertFalse(store.url(workspace: first).lastPathComponent.contains("helper-one"))
        let attributes = try FileManager.default.attributesOfItem(atPath: store.url(workspace: first).path)
        XCTAssertEqual((attributes[.posixPermissions] as? NSNumber)?.intValue, 0o600)
        draft.settings?.set(.string("individual"), at: "applicant_type")
        draft.step = .otherPeople
        XCTAssertEqual(draft.resumeStep, .documents)
    }
    func testBannerCountsAndConfiguredWorkspace() {
        XCTAssertNil(SetupDraft.banner(draft: nil, configured: true, problems: []))
        var draft = SetupDraft()
        draft.done = [.helper, .install, .disclaimer]
        XCTAssertEqual(SetupDraft.banner(draft: draft, configured: false, problems: []), "Finish setup (3 of 12)")
        draft.settings = .object(["applicant_type": .string("individual")])
        XCTAssertEqual(draft.completedCount, 4)
        draft.done.insert(.otherPeople)
        XCTAssertEqual(draft.completedCount, 4)
        let checks = [SetupCheck(level: "ok", label: "Python", detail: "Ready"), SetupCheck(level: "fail", label: "Photo", detail: "Missing"), SetupCheck(level: "warn", label: "Backups", detail: "Old")]
        XCTAssertEqual(SetupDraft.banner(draft: draft, configured: true, problems: checks), "Setup needs attention: 2 items")
        draft.finished = true
        XCTAssertNil(SetupDraft.banner(draft: draft, configured: true, problems: []))
    }
    func testFixTargets() {
        XCTAssertEqual(SetupStep.fixing("Responsible person 2: photo not found"), .documents)
        XCTAssertEqual(SetupStep.fixing("CLEO state: Pick a state"), .cleo)
        XCTAssertEqual(SetupStep.fixing("You: date of birth"), .you)
        XCTAssertEqual(SetupStep.fixing("Browser (Chromium) not installed"), .install)
        XCTAssertEqual(SetupStep.fixing("questions not answered 11.M.1"), .eligibility)
    }
    func testActualInstallerOutputIncludingQuietCommandsAndProgressDoesNotRegress() {
        var phase = InstallPhase.starting
        let lines: [(String, InstallPhase)] = [
            ("Getting uv 0.13.6 (it installs a private Python for this folder)...", .python),
            ("Getting Python 3.13 for this folder...", .python),
            ("Using the existing .venv (Python 3.13.2)", .python),
            ("+ .venv/bin/python -m pip install --quiet --upgrade pip", .dependencies),
            ("+ .venv/bin/python -m pip install --quiet -r requirements.txt", .dependencies),
            ("+ .venv/bin/python -m playwright install chromium", .browser),
            ("Downloading Chrome for Testing 142.0", .browser),
            ("+ .venv/bin/python --version", .browser),
            ("Installed. Run ./atf to set up your trust (first run) and file.", .complete)
        ]
        for (line, expected) in lines { phase = .parse(line, current: phase); XCTAssertEqual(phase, expected, line) }
        XCTAssertEqual(InstallPhase.parse("Couldn't make the .venv folder"), .python)
        XCTAssertEqual(InstallPhase.parse("unrelated output"), .starting)
    }
}

@MainActor
final class SetupTemplateTests: XCTestCase {
    func testSharedTemplateFillingPreservesCorrectionsAndHandlesOtherPeople() {
        let form = SettingsForm()
        form.exists = false
        form.set(.string("N/A"), "firearm.model")
        form.set(.string("Edited official"), "cleo.official")
        let answers: [String: JSONValue] = ["firearm.model": .string("EXAMPLE"), "trust.name": .string("Example Family Trust"), "cleo.official": .string("Sheriff Alex Smith")]
        form.applyTemplate(answers, replacing: false)
        XCTAssertEqual(form.text("firearm.model"), "EXAMPLE")
        XCTAssertEqual(form.text("trust.name"), "Example Family Trust")
        XCTAssertEqual(form.text("cleo.official"), "Edited official")
        form.applyTemplate(answers)
        XCTAssertEqual(form.text("cleo.official"), "Sheriff Alex Smith")
        form.applyTemplate(["first_name": .string("John"), "home_address.city": .string("Example City")], person: 1)
        XCTAssertEqual(form.text("responsible_persons.1.first_name"), "John")
        XCTAssertEqual(form.text("responsible_persons.1.home_address.city"), "Example City")
    }
}
