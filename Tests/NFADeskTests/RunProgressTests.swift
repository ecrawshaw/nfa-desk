import XCTest
@testable import NFADesk

final class RunProgressTests: XCTestCase {
    private func event(_ json: String) throws -> BridgeEvent {
        try JSONDecoder().decode(BridgeEvent.self, from: Data(json.utf8))
    }

    func testStepperUsesExplicitPagesAndDoesNotInferSigningFromABanner() throws {
        var state = FilingState()
        XCTAssertEqual(state.runStep(phase: "check"), .prepare)
        XCTAssertEqual(state.runStep(phase: "stamp"), .prepare)
        XCTAssertEqual(state.runStep(phase: "browser"), .signIn)
        state.apply(try event(#"{"t":"event","kind":"banner","text":"Sign in to eForms"}"#))
        XCTAssertEqual(state.runStep(phase: "browser"), .signIn)
        XCTAssertEqual(state.browserInstruction, "Sign in to eForms")
        for (page, expected) in [("Sign in", FilingState.RunStep.signIn), ("Applicant", .fillAndVerify),
                                 ("An unfamiliar form page", .fillAndVerify), ("Electronic Documents", .upload),
                                 ("Upload attachments", .upload), ("Certify", .sign), ("Sign & Submit", .sign)] {
            let json = try JSONSerialization.data(withJSONObject: ["t": "event", "kind": "section", "name": page])
            state.apply(try JSONDecoder().decode(BridgeEvent.self, from: json))
            XCTAssertEqual(state.runStep(phase: "browser"), expected, page)
        }
        XCTAssertTrue(state.browserInstruction.isEmpty)
    }

    private static let submitBanner = "Signed & submitted. In the browser: enter the 6-digit code from your email and click Verify, then enter your eForms PIN and click Submit. Waiting up to 15 min..."

    @MainActor
    func testRealItemSequencesThroughStateAndJobReplay() async throws {
        let job = FilingJob()
        var state = FilingState()
        func replay(_ fields: [String: Any]) throws {
            let data = try JSONSerialization.data(withJSONObject: fields)
            job.replay([String(decoding: data, as: UTF8.self)])
            if fields["t"] as? String == "event" {
                state.apply(try JSONDecoder().decode(BridgeEvent.self, from: data))
            }
            XCTAssertEqual(job.progress, state)
            XCTAssertNil(job.error)
        }
        try replay(["t": "phase", "name": "browser"])
        XCTAssertEqual(state.runStep(phase: job.phase), .signIn)
        for (index, attachment) in ["Trust document", "Attachments"].enumerated() {
            try replay(["t": "event", "kind": "row", "serial": "A\(index)"])
            // The first item waits for sign-in; later ones reuse the signed-in browser.
            XCTAssertEqual(state.runStep(phase: job.phase), index == 0 ? .signIn : .fillAndVerify)
            XCTAssertFalse(state.currentGroupComplete)
            let sections: [(String, FilingState.RunStep)] = [
                ("Applicant type", .fillAndVerify), ("Intended use", .fillAndVerify),
                ("Application", .fillAndVerify), ("Applicant", .fillAndVerify),
                ("Responsible person", .fillAndVerify), ("Responsible person 2", .fillAndVerify),
                ("CLEO", .fillAndVerify), ("Firearm: manufacturer", .fillAndVerify),
                ("Firearm: details", .fillAndVerify), ("Firearm: supporting documents", .upload),
                (attachment, .upload), ("Read-back check", .upload), ("Certify", .sign)
            ]
            var previous = state.runStep(phase: job.phase)
            for (page, expected) in sections {
                try replay(["t": "event", "kind": "section", "name": page])
                XCTAssertEqual(state.runStep(phase: job.phase), expected, page)
                XCTAssertGreaterThanOrEqual(expected.rawValue, previous.rawValue)
                previous = expected
                let subtitle = page == "Read-back check" ? "Checking every field before signing"
                    : expected == .sign ? "Signing"
                    : "\(expected == .upload ? "Uploading" : "Filling"): \(page)"
                XCTAssertEqual(state.runSubtitle(phase: job.phase), subtitle)
            }
            try replay(["t": "event", "kind": "banner", "text": Self.submitBanner])
            XCTAssertTrue(state.yourTurn)
            XCTAssertEqual(state.browserInstruction, Self.submitBanner)
            XCTAssertEqual(state.runStep(phase: job.phase), .sign)
            XCTAssertFalse(state.stepComplete(.sign, phase: job.phase))
            try replay(["t": "event", "kind": "done", "number": "2026-\(index)"])
            XCTAssertTrue(state.currentGroupComplete)
            XCTAssertFalse(state.yourTurn)
            XCTAssertTrue(state.browserInstruction.isEmpty)
            XCTAssertEqual(state.runSubtitle(phase: job.phase), "Submitted · 2026-\(index)")
            XCTAssertTrue(FilingState.RunStep.allCases.allSatisfy { state.stepComplete($0, phase: job.phase) })
        }
        try replay(["t": "event", "kind": "section", "name": "CLEO copies of the Form 1s"])
        try replay(["t": "event", "kind": "step", "text": "Downloading CLEO copies"])
        try replay(["t": "question", "id": 42, "kind": "continue", "text": "Press Enter to log out and close the browser..."])
        XCTAssertEqual(state.runStep(phase: job.phase), .sign)
        XCTAssertEqual(state.runSubtitle(phase: job.phase), "Submitted · 2026-1")
        XCTAssertTrue(FilingState.RunStep.allCases.allSatisfy { state.stepComplete($0, phase: job.phase) })
        XCTAssertTrue(job.question?.isBrowserFinish == true)
        XCTAssertEqual(job.question?.id, 42)
        XCTAssertTrue(job.running)
        try replay(["t": "phase", "name": "result"])
        XCTAssertEqual(state.runSubtitle(phase: job.phase), "Submitted · 2026-1")
    }

    func testSubmitBannerAdvancesToSignAndLateSectionsCannotRegress() throws {
        var state = FilingState()
        state.apply(try event(#"{"t":"event","kind":"section","name":"Applicant"}"#))
        let data = try JSONSerialization.data(withJSONObject: ["t": "event", "kind": "banner", "text": Self.submitBanner])
        state.apply(try JSONDecoder().decode(BridgeEvent.self, from: data))
        XCTAssertEqual(state.runStep(phase: "browser"), .sign)
        state.apply(try event(#"{"t":"event","kind":"section","name":"Applicant"}"#))
        XCTAssertEqual(state.runStep(phase: "browser"), .sign)
        state.apply(try event(#"{"t":"event","kind":"section","name":"Trust document"}"#))
        XCTAssertEqual(state.runStep(phase: "browser"), .sign)
    }

    func testFinishQuestionRequiresContinueAndLogoutInstruction() throws {
        for (kind, text, finish) in [("continue", "Press Enter to log out and close the browser...", true),
                                     ("continue", "Continue?", false),
                                     ("yesno", "Log out and close the browser?", false)] {
            let data = try JSONSerialization.data(withJSONObject: ["t": "question", "kind": kind, "id": 7, "text": text])
            XCTAssertEqual(try FilingMessage.parse(String(decoding: data, as: UTF8.self)).isBrowserFinish, finish)
        }
    }

    func testPracticeDoneWithoutANumberAndPreviousFinishedItemAreSeparateFromCurrent() throws {
        var state = FilingState()
        state.apply(try event(#"{"t":"event","kind":"row","serial":"A101"}"#))
        state.apply(try event(#"{"t":"event","kind":"expect","label":"Model","want":"EX1","got":"EX1","ok":true}"#))
        state.apply(try event(#"{"t":"event","kind":"done"}"#))
        XCTAssertTrue(state.groups[0].completed)
        XCTAssertNil(state.groups[0].number)
        state.apply(try event(#"{"t":"event","kind":"row","serial":"A102"}"#))
        XCTAssertEqual(state.lastFinishedGroup?.serial, "A101")
        XCTAssertEqual(state.lastFinishedGroup?.reads.first?.label, "Model")
        XCTAssertFalse(state.groups[1].completed)
    }

    func testFailureWithNoPageAndReadMismatchAreNotVerified() throws {
        var state = FilingState()
        state.apply(try event(#"{"t":"event","kind":"row","serial":"A101"}"#))
        state.apply(try event(#"{"t":"event","kind":"error","text":"Could not prepare item"}"#))
        XCTAssertTrue(state.groups[0].hasFailure)
        XCTAssertNil(state.lastFinishedGroup)
        state.apply(try event(#"{"t":"event","kind":"row","serial":"A102"}"#))
        state.apply(try event(#"{"t":"event","kind":"expect","label":"Caliber","want":"30","got":"9","ok":false}"#))
        XCTAssertTrue(state.groups[1].hasFailure)
    }

    func testReadOnlySuccessClosesSectionButInterruptionKeepsItStopped() throws {
        var state = FilingState()
        state.apply(try event(#"{"t":"event","kind":"section","name":"Searching APPROVED Form 1s"}"#))
        var interrupted = state
        state.finish(successfully: true)
        interrupted.finish(successfully: false)
        XCTAssertEqual(state.groups[0].pages[0].state, .ok)
        XCTAssertEqual(interrupted.groups[0].pages[0].state, .stopped)
        XCTAssertNil(state.groups[0].number)
        XCTAssertFalse(state.yourTurn)
    }

    @MainActor
    func testJobRecordsReceiptTimesAndAllEventFieldsForRunMode() async throws {
        let job = FilingJob()
        let first = Date(timeIntervalSince1970: 10)
        let second = first.addingTimeInterval(2)
        try job.receive(#"{"t":"phase","name":"browser"}"#, at: first)
        try job.receive(#"{"t":"event","kind":"row","serial":"A101","caliber":"30"}"#, at: second)
        try job.receive(#"{"t":"event","kind":"expect","label":"Model","want":"EX1","got":"EX1","ok":true}"#, at: second)
        XCTAssertEqual(job.phase, "browser")
        XCTAssertEqual(job.activity.map(\.date), [first, second, second])
        XCTAssertEqual(job.activity.map(\.id), [0, 1, 2])
        XCTAssertEqual(job.events.count, 2)
        XCTAssertEqual(job.progress.groups[0].caliber, "30")
        XCTAssertEqual(job.progress.groups[0].reads[0].want, "EX1")
        XCTAssertNil(job.submittedNumber(for: "A101"))
    }

    @MainActor
    func testSubmittedNumberPrefersDoneAndFallsBackOnlyToSubmittedResults() async throws {
        let job = FilingJob()
        try job.receive(#"{"t":"event","kind":"row","serial":"A101"}"#)
        try job.receive(#"{"t":"event","kind":"done","number":"NEW-123"}"#)
        try job.receive(#"{"t":"result","items":[{"serial":"A101","status":"filed","application_number":"OLD-123","submitted":false},{"serial":"A102","status":"filed","application_number":"456","submitted":true},{"serial":"A103","status":"pending","application_number":"789","submitted":false}]}"#)
        XCTAssertEqual(job.submittedNumber(for: "A101"), "NEW-123")
        XCTAssertEqual(job.submittedNumber(for: "A102"), "456")
        XCTAssertNil(job.submittedNumber(for: "A103"))
        XCTAssertNil(job.submittedNumber(for: "missing"))
    }

    @MainActor
    func testFailedRefileAndLegacyResultsDoNotClaimSubmission() async throws {
        let job = FilingJob()
        try job.receive(#"{"t":"event","kind":"row","serial":"A101"}"#)
        try job.receive(#"{"t":"event","kind":"error","text":"Read-back failed"}"#)
        try job.receive(#"{"t":"result","items":[{"serial":"A101","status":"filed","application_number":"OLD-123","submitted":false},{"serial":"A102","status":"filed","application_number":"OLD-456"},{"serial":"A103","status":"filed","application_number":"OLD-789","submitted":null},{"serial":"A104","status":"filed","application_number":"","submitted":true}]}"#)
        for serial in ["A101", "A102", "A103", "A104"] {
            XCTAssertNil(job.submittedNumber(for: serial))
        }
        XCTAssertTrue(job.result?.items.prefix(3).allSatisfy { !$0.submitted } == true)
        XCTAssertTrue(job.progress.groups[0].hasFailure)
    }

    @MainActor
    func testMalformedReplayDoesNotMutateProgressAndQuestionsKeepTheirKinds() async throws {
        let job = FilingJob()
        XCTAssertThrowsError(try job.receive("not JSON"))
        XCTAssertTrue(job.activity.isEmpty)
        for kind in ["continue", "yesno", "text"] {
            let json = try JSONSerialization.data(withJSONObject: ["t": "question", "kind": kind, "id": 7, "text": "Confirm this detail"])
            try job.receive(String(decoding: json, as: UTF8.self))
            XCTAssertEqual(job.question?.kind, kind)
            XCTAssertEqual(job.question?.id, 7)
        }
        XCTAssertTrue(job.events.isEmpty)
        job.interrupt() // An idle job must not be marked as stopped.
        XCTAssertFalse(job.stopRequested)
    }

    @MainActor
    func testApprovalsReportIsACompleteOutcomeWithoutAFilingResult() async throws {
        let job = FilingJob()
        try job.receive(#"{"t":"event","kind":"section","name":"Searching APPROVED Form 1s"}"#)
        try job.receive(#"{"t":"approvals","total":0,"suppressors":0,"other_nfa":"","unreadable":0,"matched":[],"differs":[],"unknown":[],"disapproved":[],"marked_disapproved":[],"correction":[],"unsure":[],"pending_submitted":[],"recorded_filed":[],"waiting":[],"updated":0,"added":0,"new_nfa":0,"misread":0,"sent_to_server":0,"alerts":[]}"#)
        job.finished(0)
        XCTAssertNotNil(job.approvals)
        XCTAssertNil(job.result)
        XCTAssertNil(job.error)
        XCTAssertFalse(job.running)
        XCTAssertEqual(job.progress.groups[0].pages[0].state, .ok)
    }

    @MainActor
    func testFinishQuestionAndResultKeepRunActiveUntilProcessExits() async throws {
        let job = FilingJob()
        job.replay([#"{"t":"phase","name":"browser"}"#])
        try job.receive(#"{"t":"event","kind":"row","serial":"A101"}"#)
        try job.receive(#"{"t":"event","kind":"done","number":"123"}"#)
        try job.receive(#"{"t":"question","id":1,"kind":"continue","text":"Press Enter to log out and close the browser..."}"#)
        XCTAssertTrue(job.running)
        XCTAssertTrue(job.question?.isBrowserFinish == true)

        try job.receive(#"{"t":"result","items":[],"packets":[],"cleo_later":0}"#)
        XCTAssertTrue(job.running)
        XCTAssertNotNil(job.question)
        XCTAssertEqual(job.submittedNumber(for: "A101"), "123")

        job.finished(0)
        XCTAssertFalse(job.running)
        XCTAssertNil(job.question)
        XCTAssertNil(job.error)
    }

    @MainActor
    func testUnexpectedExitPreservesSubmittedNumbersAndStopsUnfinishedSections() async throws {
        let job = FilingJob()
        try job.receive(#"{"t":"event","kind":"row","serial":"A101"}"#)
        try job.receive(#"{"t":"event","kind":"done","number":"123"}"#)
        try job.receive(#"{"t":"event","kind":"row","serial":"A102"}"#)
        try job.receive(#"{"t":"event","kind":"section","name":"Firearm"}"#)
        try job.receive(#"{"t":"question","id":1,"kind":"continue","text":"Continue?"}"#)
        try job.receive(#"{"t":"result","items":[],"packets":[],"cleo_later":0}"#)
        job.finished(130)
        XCTAssertEqual(job.submittedNumber(for: "A101"), "123")
        XCTAssertNotNil(job.error)
        XCTAssertNil(job.question)
        XCTAssertEqual(job.progress.groups.last?.pages.last?.state, .stopped)
    }

}
