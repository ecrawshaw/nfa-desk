import XCTest
@testable import NFADesk

final class ModelTests: XCTestCase {
    func testSnapshotDecodesAndSearches() throws {
        let json = #"{"items":[{"id":"a","serial":"DEMO2","kind":"Silencer","caliber":"22","length":"10","status":"filed","filed":"","approved":"","application":"12345678","eform":"","conditions":"","design":"Example","built":false,"pdf":""}],"remote":false,"seen":"","configured":true}"#
        let snapshot = try JSONDecoder().decode(Snapshot.self, from: Data(json.utf8))
        let item = try XCTUnwrap(snapshot.items.first)
        XCTAssertTrue(item.isWaiting)
        XCTAssertTrue(item.matches("demo"))
        XCTAssertTrue(item.matches("EXAMPLE"))
        XCTAssertFalse(item.matches("nonexistent"))
        XCTAssertEqual(InventoryItem.masked(item.application), "…5678")
        XCTAssertEqual(InventoryItem.masked(""), "")
        XCTAssertFalse(item.manual)
        let marked = json.replacingOccurrences(of: #""pdf":"""#, with: #""pdf":"","manual":true"#)
        XCTAssertEqual(try JSONDecoder().decode(Snapshot.self, from: Data(marked.utf8)).items.first?.manual, true)
    }
}
