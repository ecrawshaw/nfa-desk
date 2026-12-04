import AppKit
import XCTest
@testable import NFADesk

@MainActor
final class TemplateBuilderTests: XCTestCase {
    func testSignaturePngIsOnlyTheInkedArea() throws {
        XCTAssertNil(SignaturePadView.png([]))
        XCTAssertNil(SignaturePadView.png([[CGPoint(x: 5, y: 5)]]))
        let data = try XCTUnwrap(SignaturePadView.png([[CGPoint(x: 100, y: 80), CGPoint(x: 160, y: 60), CGPoint(x: 220, y: 90)]]))
        XCTAssertEqual(Array(data.prefix(4)), [0x89, 0x50, 0x4E, 0x47])
        let image = try XCTUnwrap(NSBitmapImageRep(data: data))
        XCTAssertEqual(image.pixelsWide, Int((120 + 12) * 3), accuracy: 3)   // the strokes' width plus padding, at 3x
        XCTAssertTrue(image.hasAlpha)
    }

    func testBuiltDecodesTheEngineAnswer() throws {
        let json = #"{"atf": "/x/5320.23_A.pdf", "cleo": "/x/5320.23_A.cleo.pdf", "previews": ["/x/p1.png", "/x/p2.png"]}"#
        let built = try JSONDecoder().decode(TemplateBuilt.self, from: Data(json.utf8))
        XCTAssertEqual(built.previews.count, 2)
        XCTAssertEqual(built.cleo, "/x/5320.23_A.cleo.pdf")
    }
}
