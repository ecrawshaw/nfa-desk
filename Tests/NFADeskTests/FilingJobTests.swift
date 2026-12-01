import XCTest
@testable import NFADesk

final class FilingJobTests: XCTestCase {
    @MainActor
    func testAnsweredClearsOnlyTheMatchingQuestion() throws {
        let job = FilingJob()
        try job.receive(#"{"t":"phase","name":"browser"}"#)
        try job.receive(#"{"t":"question","id":7,"kind":"continue","text":"Log in to eForms in the browser window."}"#)
        try job.receive(#"{"t":"answered","id":6}"#)
        XCTAssertEqual(job.question?.id, 7)
        try job.receive(#"{"t":"answered","id":7}"#)
        XCTAssertNil(job.question)
        XCTAssertEqual(job.activity.last?.message.id, 7)
        XCTAssertEqual(job.activity.last?.message.t, "answered")
        XCTAssertEqual(job.phase, "browser")
        XCTAssertNil(job.error)
    }

    @MainActor
    func testReplayUsesLiveProtocolWithoutAProcess() {
        let job = FilingJob()
        job.replay([])
        XCTAssertFalse(job.running)
        job.replay([#"{"t":"future"}"#])
        XCTAssertFalse(job.running)
        job.replay(RunPreview.lines)
        XCTAssertTrue(job.running)
        XCTAssertEqual(job.phase, "browser")
        XCTAssertEqual(job.stampedSerials, (12...16).map { "EX1-00\($0)" })
        XCTAssertEqual(job.activity.count, RunPreview.lines.count + 1)
        XCTAssertEqual(job.progress.lastFinishedGroup?.serial, "EX1-0012")
        XCTAssertEqual(job.submittedNumber(for: "EX1-0012"), "2026-EXAMPLE-0012")
        XCTAssertEqual(job.progress.lastFinishedGroup?.reads.count, 4)
        XCTAssertTrue(job.progress.lastFinishedGroup?.reads.allSatisfy(\.ok) == true)
        XCTAssertEqual(job.progress.groups.last?.serial, "EX1-0013")
        XCTAssertTrue(job.progress.yourTurn)
        XCTAssertEqual(job.progress.runStep(phase: job.phase), .sign)
        XCTAssertEqual(job.question?.kind, "yesno")
        job.answer(1, "yes")
        XCTAssertEqual(job.question?.id, 1)
        XCTAssertNil(job.error)
        job.interrupt()
        XCTAssertFalse(job.stopRequested)
        job.replay([#"{"t":"result","items":[],"packets":[],"cleo_later":0}"#])
        XCTAssertFalse(job.running)
        XCTAssertNotNil(job.result)
    }

    func testProtocolLinesAndAllEventFields() throws {
        // Concrete examples of every stdout message in protocol/filing.py's contract.
        let lines = [
            #"{"t":"phase","name":"stamp"}"#,
            #"{"t":"stamped","serial":"A101","people":2}"#,
            #"{"t":"event","kind":"expect","text":"Read-back","serial":"A101","caliber":"30","label":"Model","want":"EX1","got":"EX1","ok":true,"number":"123456","name":"Firearm"}"#,
            #"{"t":"question","id":7,"kind":"yesno","text":"Continue? [y/n]"}"#,
            #"{"t":"result","items":[{"serial":"A101","status":"filed","application_number":"123456"}],"packets":[{"person":1,"path":"/tmp/cleo.pdf","applications":1,"missing":[]}],"cleo_later":0}"#,
            #"{"t":"error","message":"Stopped. The browser was logged out and closed."}"#
        ]
        let messages = try lines.map(FilingMessage.parse)
        XCTAssertEqual(messages[0].name, "stamp")
        XCTAssertEqual(messages[1].people, 2)
        let event = messages[2]
        XCTAssertEqual(event.kind, "expect")
        XCTAssertEqual(event.text, "Read-back")
        XCTAssertEqual(event.serial, "A101")
        XCTAssertEqual(event.caliber, "30")
        XCTAssertEqual(event.label, "Model")
        XCTAssertEqual(event.want, "EX1")
        XCTAssertEqual(event.got, "EX1")
        XCTAssertEqual(event.ok, true)
        XCTAssertEqual(event.number, "123456")
        XCTAssertEqual(event.name, "Firearm")
        XCTAssertEqual(messages[3].id, 7)
        XCTAssertEqual(messages[3].kind, "yesno")
        XCTAssertEqual(messages[4].items?.first?.application_number, "123456")
        XCTAssertEqual(messages[4].packets?.first?.path, "/tmp/cleo.pdf")
        XCTAssertEqual(messages[4].cleo_later, 0)
        XCTAssertEqual(messages[5].message, "Stopped. The browser was logged out and closed.")
    }

    func testFramingAcrossEveryByteIncludingUnicodeAndFinalLine() throws {
        let first = #"{"t":"event","kind":"info","text":"Checked ✔"}"#
        let last = #"{"t":"phase","name":"result"}"#
        var parser = FilingLineParser()
        var lines: [String] = []
        for byte in Data((first + "\r\n\n" + last).utf8) {
            lines += parser.feed(Data([byte]))
        }
        XCTAssertEqual(lines.count, 1)
        lines += parser.feed(Data(), finish: true)
        XCTAssertEqual(lines.count, 2)
        XCTAssertEqual(try FilingMessage.parse(lines[0]).text, "Checked ✔")
        XCTAssertEqual(try FilingMessage.parse(lines[1]).name, "result")
        XCTAssertTrue(parser.feed(Data(), finish: true).isEmpty)
    }

    func testMalformedLineThrowsAndUnknownFieldsAreTolerated() throws {
        XCTAssertThrowsError(try FilingMessage.parse("not JSON"))
        XCTAssertEqual(try FilingMessage.parse(#"{"t":"future","extra":123}"#).t, "future")
        for kind in ["continue", "yesno", "text"] {
            let line = "{\"t\":\"question\",\"id\":1,\"kind\":\"\(kind)\",\"text\":\"1. First\\n2. Second\"}"
            XCTAssertEqual(try FilingMessage.parse(line).text, "1. First\n2. Second")
        }
    }
}
