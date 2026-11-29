import XCTest
@testable import NFADesk

final class GuiSessionTests: XCTestCase {
    func testAnsiRendererSplitsLinesAndDropsEscapes() {
        var r = AnsiRenderer()
        r.feed("\u{1b}[32m✔\u{1b}[0m Saved\nsecond ")
        r.feed("half\u{1b}[")  // an escape cut between chunks
        r.feed("1mbold\u{1b}[0m\n")
        let lines = r.allLines.map { String($0.text.characters) }
        XCTAssertEqual(lines, ["✔ Saved", "second halfbold"])
    }

    func testAnsiRendererCarriageReturnRedrawsAndOscIsSkipped() {
        var r = AnsiRenderer()
        r.feed("10%\r50%\r100%\n\u{1b}]8;id=1;https://example.com\u{1b}\\link\u{1b}]8;;\u{1b}\\\n")
        XCTAssertEqual(r.allLines.map { String($0.text.characters) }, ["100%", "link"])
    }

    func testAnsiRendererClear() {
        var r = AnsiRenderer()
        r.feed("a\nb")
        r.clear()
        XCTAssertTrue(r.allLines.isEmpty)
    }

    func testAskEventDecodes() throws {
        let json = #"{"t":"ask","id":3,"kind":"select","message":"What next?","error":null,"choices":[{"title":"Inventory","disabled":null,"checked":false},{"title":"Build","disabled":"none approved","checked":false}],"default_index":1}"#
        let event = try JSONDecoder().decode(BridgeEvent.self, from: Data(json.utf8))
        let prompt = try XCTUnwrap(event.prompt)
        XCTAssertEqual(prompt.kind, .select)
        XCTAssertEqual(prompt.choices.count, 2)
        XCTAssertEqual(prompt.choices[1].disabled, "none approved")
        XCTAssertEqual(prompt.defaultIndex, 1)
        XCTAssertFalse(prompt.deliberate)
    }

    func testDeliberateConfirmDecodes() throws {
        let json = #"{"t":"ask","id":4,"kind":"confirm","message":"Confirm and open the browser?","error":null,"default_bool":false,"deliberate":true}"#
        let prompt = try XCTUnwrap(try JSONDecoder().decode(BridgeEvent.self, from: Data(json.utf8)).prompt)
        XCTAssertEqual(prompt.kind, .confirm)
        XCTAssertTrue(prompt.deliberate)
        XCTAssertFalse(prompt.defaultBool)
    }

    func testUnknownKindIsIgnored() throws {
        let json = #"{"t":"ask","id":5,"kind":"password","message":"PIN"}"#
        XCTAssertNil(try JSONDecoder().decode(BridgeEvent.self, from: Data(json.utf8)).prompt)
    }

    private func event(_ json: String) throws -> BridgeEvent {
        try JSONDecoder().decode(BridgeEvent.self, from: Data(json.utf8))
    }

    func testFilingStateTicksPagesReadsAndYourTurn() throws {
        var f = FilingState()
        f.apply(try event(#"{"t":"filing","kind":"row","serial":"A101","caliber":"30"}"#))
        f.apply(try event(#"{"t":"filing","kind":"section","name":"Applicant"}"#))
        f.apply(try event(#"{"t":"filing","kind":"expect","label":"Caliber","want":"30","got":"30","ok":true}"#))
        f.apply(try event(#"{"t":"filing","kind":"section","name":"Certify"}"#))
        XCTAssertEqual(f.groups[0].pages.map(\.state), [.ok, .running])
        f.apply(try event(#"{"t":"filing","kind":"banner","text":"Signed"}"#))
        XCTAssertTrue(f.yourTurn)
        XCTAssertEqual(f.groups[0].pages.map(\.state), [.ok, .ok])
        f.apply(try event(#"{"t":"filing","kind":"done","serial":"A101","number":"…6789"}"#))
        XCTAssertFalse(f.yourTurn)
        XCTAssertEqual(f.groups[0].number, "…6789")
        f.apply(try event(#"{"t":"filing","kind":"row","serial":"A102","caliber":"30"}"#))
        f.apply(try event(#"{"t":"filing","kind":"section","name":"Firearm"}"#))
        f.apply(try event(#"{"t":"filing","kind":"error","text":"Caliber mismatch: not submitting"}"#))
        XCTAssertTrue(f.groups[1].failed)
        XCTAssertEqual(f.groups[1].notes.first?.text, "Caliber mismatch: not submitting")
        XCTAssertEqual(f.groups.count, 2)
    }

    func testSectionsWithoutARowGoToASessionGroup() throws {
        var f = FilingState()
        f.apply(try event(#"{"t":"filing","kind":"section","name":"Searching APPROVED Form 1s"}"#))
        f.end()
        XCTAssertEqual(f.groups.first?.serial, "")
        XCTAssertEqual(f.groups.first?.pages.first?.state, .stopped)
    }
}
