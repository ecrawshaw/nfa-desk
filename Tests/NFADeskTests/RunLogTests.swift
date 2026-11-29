import XCTest
@testable import NFADesk

final class RunLogTests: XCTestCase {
    private func temporaryDirectory() -> URL {
        FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    }

    private func records(_ url: URL) throws -> [[String: Any]] {
        try String(contentsOf: url, encoding: .utf8).split(separator: "\n").map {
            try XCTUnwrap(JSONSerialization.jsonObject(with: Data($0.utf8)) as? [String: Any])
        }
    }

    func testWritesRawOutputStderrAndOnlyButtonAnswersImmediately() throws {
        let directory = temporaryDirectory()
        defer { try? FileManager.default.removeItem(at: directory) }
        let date = Date(timeIntervalSince1970: 1_800_000_000)
        let log = try RunLog(directory: directory, kind: "practice", at: date)
        let raw = #"{"t":"event", "kind":"warn","text":"Check ✔","unknown":42}"#
        try log.stdout(raw, at: date)
        // Read while the writer is still alive: no close/endRun is needed to persist a line.
        XCTAssertEqual(try records(log.url).count, 1)
        XCTAssertTrue(try String(contentsOf: log.url, encoding: .utf8).contains(raw))
        try log.stderr("Traceback: \"failed\"\t✔", at: date)
        try log.stdout("malformed output", at: date)
        try log.answer(id: 1, kind: "yesno", value: "y")
        try log.answer(id: 2, kind: "continue", value: "")
        try log.answer(id: 3, kind: "text", value: "private answer")
        try log.answer(id: 4, kind: "yesno", value: "private answer")
        let entries = try records(log.url)
        XCTAssertEqual(entries.count, 5)
        XCTAssertEqual((entries[0]["raw"] as? [String: Any])?["unknown"] as? Int, 42)
        XCTAssertEqual(entries[0]["timestamp"] as? String, ISO8601DateFormatter().string(from: date))
        XCTAssertEqual(entries[1]["t"] as? String, "stderr")
        XCTAssertEqual(entries[1]["text"] as? String, "Traceback: \"failed\"\t✔")
        XCTAssertEqual(entries[2]["text"] as? String, "malformed output")
        XCTAssertEqual(entries[3]["value"] as? String, "y")
        XCTAssertEqual(entries[4]["value"] as? String, "")
        XCTAssertFalse(try String(contentsOf: log.url, encoding: .utf8).contains("private answer"))
    }

    func testRotationKeepsNewest50AndSameSecondRunsHaveDistinctFiles() throws {
        let directory = temporaryDirectory()
        defer { try? FileManager.default.removeItem(at: directory) }
        var urls: [URL] = []
        for index in 0..<55 {
            let log = try RunLog(directory: directory, kind: "file")
            try log.stderr("run \(index)")
            urls.append(log.url)
        }
        let files = try RunLog.files(in: directory)
        XCTAssertEqual(files.count, 50)
        XCTAssertEqual(Set(urls).count, 55)
        XCTAssertEqual(Set(files.map(\.lastPathComponent)), Set(urls.suffix(50).map(\.lastPathComponent)))
        XCTAssertEqual(files.first?.lastPathComponent, urls.last?.lastPathComponent)
        XCTAssertFalse(FileManager.default.fileExists(atPath: urls[0].path))
    }

    func testConcurrentPipesProduceCompleteRecords() throws {
        let directory = temporaryDirectory()
        defer { try? FileManager.default.removeItem(at: directory) }
        let log = try RunLog(directory: directory, kind: "approvals")
        DispatchQueue.concurrentPerform(iterations: 100) { index in
            do {
                if index.isMultiple(of: 2) { try log.stdout("{\"t\":\"event\",\"index\":\(index)}") }
                else { try log.stderr("line \(index)") }
            } catch { XCTFail("Concurrent log write failed: \(error)") }
        }
        XCTAssertEqual(try records(log.url).count, 100)
    }

    @MainActor
    func testPreviewReplayAndReceiveNeverCreateLogs() throws {
        let directory = temporaryDirectory()
        defer { try? FileManager.default.removeItem(at: directory) }
        let job = FilingJob(logDirectory: directory)
        job.replay(RunPreview.lines)
        try job.receive(#"{"t":"event","kind":"warn","text":"Example warning"}"#)
        job.finished(1)
        XCTAssertNil(job.logURL)
        XCTAssertFalse(FileManager.default.fileExists(atPath: directory.path))
    }
}
