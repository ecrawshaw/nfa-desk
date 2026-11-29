import XCTest
@testable import NFADesk

final class FilingConfirmationTests: XCTestCase {
    private func plan(items: Bool = true, problems: [String] = []) -> FilePlan {
        FilePlan(items: items ? [.init(serial: "A101", caliber: "30", overall_length: "12",
                                      model: "Example", type: "Suppressor")] : [],
                 problems: problems, individual: true, others: [], ssn_question: "your SSN",
                 cleo_line: "CLEO", answers_line: "")
    }

    private func canConfirm(_ plan: FilePlan?, armed: Bool = true, loading: Bool = false,
                            running: Bool = false, hasWorkspace: Bool = true, hasActiveRun: Bool = false,
                            force: Bool = false, acknowledged: Bool = false) -> Bool {
        FilingConfirmation.canConfirm(plan: plan, armed: armed, loading: loading, running: running,
                                      hasWorkspace: hasWorkspace, hasActiveRun: hasActiveRun,
                                      force: force, acknowledged: acknowledged)
    }

    func testLoadedReviewRequiresArmingIncludingAfterRemoval() {
        let initial = plan()
        XCTAssertFalse(canConfirm(nil, armed: false, loading: true))
        XCTAssertFalse(canConfirm(initial, armed: false))
        XCTAssertTrue(canConfirm(initial))
        // Removal invalidates the old review immediately. A newly loaded plan must arm again.
        XCTAssertFalse(canConfirm(initial, loading: true))
        XCTAssertFalse(canConfirm(nil))
        let reloaded = plan()
        XCTAssertFalse(canConfirm(reloaded, armed: false))
        XCTAssertTrue(canConfirm(reloaded))
    }

    func testEverySafetyConditionBlocksConfirmation() {
        let review = plan()
        XCTAssertFalse(canConfirm(review, running: true))
        XCTAssertFalse(canConfirm(review, hasWorkspace: false))
        XCTAssertFalse(canConfirm(review, hasActiveRun: true))
        XCTAssertFalse(canConfirm(plan(problems: ["Fix this item first"])))
        XCTAssertFalse(canConfirm(plan(items: false)))
        XCTAssertFalse(canConfirm(review, force: true))
        XCTAssertTrue(canConfirm(review, force: true, acknowledged: true))
        XCTAssertFalse(canConfirm(review, armed: false, force: true, acknowledged: true))
        XCTAssertFalse(canConfirm(review, loading: true, force: true, acknowledged: true))
    }
}
