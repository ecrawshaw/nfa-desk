import XCTest
@testable import NFADesk

final class JSONValueTests: XCTestCase {
    func testRoundTripPreservesUnknownValuesAndTypes() throws {
        let data = Data(#"{"unknown":{"flag":true,"nothing":null,"number":123.125,"list":[false,4,"5"]},"cleo":{"address":{"zip":"00123"}}}"#.utf8)
        var tree = try JSONDecoder().decode(JSONValue.self, from: data)
        let unknown = tree.value(at: "unknown")
        tree.set(.string("02134"), at: "cleo.address.zip")
        let decoded = try JSONDecoder().decode(JSONValue.self, from: JSONEncoder().encode(tree))
        XCTAssertEqual(decoded.value(at: "unknown"), unknown)
        XCTAssertEqual(decoded.value(at: "cleo.address.zip"), .string("02134"))
        XCTAssertEqual(decoded.value(at: "unknown.flag"), .bool(true))
        XCTAssertEqual(decoded.value(at: "unknown.number"), .number(Decimal(string: "123.125")!))
        XCTAssertEqual(decoded.value(at: "unknown.nothing"), .null)
    }

    func testCreatesNestedObjectsAndArraysWithoutLosingSiblings() {
        var tree = JSONValue.object(["extension": .bool(true)])
        tree.set(.string("01/02/1990"), at: "responsible_persons.0.dob")
        tree.set(.string("Texas"), at: "responsible_persons.0.home_address.state")
        tree.set(.string("Jane"), at: "responsible_persons.2.first_name")
        XCTAssertEqual(tree.value(at: "responsible_persons.0.dob"), .string("01/02/1990"))
        XCTAssertEqual(tree.value(at: "responsible_persons.0.home_address.state"), .string("Texas"))
        XCTAssertEqual(tree.value(at: "responsible_persons.1"), .null)
        XCTAssertEqual(tree.value(at: "responsible_persons.2.first_name"), .string("Jane"))
        XCTAssertEqual(tree.value(at: "extension"), .bool(true))
    }

    func testMissingAndInvalidArrayReadsAndWrites() {
        var tree = JSONValue.array([.object(["name": .string("A")])])
        XCTAssertNil(tree.value(at: "9.name"))
        XCTAssertNil(tree.value(at: "-1"))
        XCTAssertNil(tree.value(at: "name"))
        XCTAssertNil(tree.value(at: "0.name.child"))
        let original = tree
        tree.set(.string("invalid"), at: "bad.path")
        tree.set(.string("invalid"), at: "-1.name")
        XCTAssertEqual(tree, original)
        tree.set(.string("B"), at: "0.name")
        XCTAssertEqual(tree.value(at: "0.name"), .string("B"))
    }

    func testLiteralDottedAndNumericObjectKeys() {
        var tree = JSONValue.object(["copies": .object([:])])
        tree.set(.string("No"), at: ["individual", "answers", "11.M.1"])
        tree.set(.string("signed.pdf"), at: "copies.2")
        XCTAssertEqual(tree.value(at: ["individual", "answers", "11.M.1"]), .string("No"))
        XCTAssertEqual(tree.value(at: "copies"), .object(["2": .string("signed.pdf")]))
        XCTAssertNil(tree.value(at: "individual.answers.11.M.1"))
    }

    func testEmptyPathAndFoundationTransport() throws {
        var tree = JSONValue.null
        tree.set(.object(["key": .string("value")]), at: [String]())
        XCTAssertEqual(tree.value(at: ""), tree)
        let transport = try XCTUnwrap(try tree.foundationObject() as? [String: Any])
        XCTAssertEqual(transport["key"] as? String, "value")
    }
}
