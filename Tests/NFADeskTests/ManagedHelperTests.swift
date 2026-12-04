import Foundation
import XCTest
@testable import NFADesk

final class ManagedHelperTests: XCTestCase {
    private var root: URL!
    private var helper: ManagedHelper {
        ManagedHelper(bundle: root.appendingPathComponent("App/helper"), folder: root.appendingPathComponent("User/helper"))
    }

    override func setUpWithError() throws {
        root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
    }

    override func tearDownWithError() throws {
        try FileManager.default.removeItem(at: root)
    }

    func testUpdateReplacesOnlyManagedCodeAndKeepsExecutables() throws {
        try bundleInfo("one")
        try put("old", "src/ui.py", in: helper.bundle)
        try put("remove", "src/stale.py", in: helper.bundle)
        try put("old", "atf", in: helper.bundle)
        try install()
        let protected = ["data/trust.yaml", "forms/form.pdf", "out/result", "files/document", ".venv/bin/python",
                         ".uv/bin/uv", ".browser-profile/profile", "src/local.py"]
        for path in protected { try put(path, path, in: helper.folder) }
        try put("locally edited", "src/ui.py", in: helper.folder)
        try put("new", "src/ui.py", in: helper.bundle)
        let command = try put("new", "atf", in: helper.bundle)
        try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: command.path)
        try FileManager.default.removeItem(at: helper.bundle.appendingPathComponent("src/stale.py"))
        try bundleInfo("two")
        try install()

        XCTAssertEqual(try get("src/ui.py", in: helper.folder), "new")
        XCTAssertFalse(exists("src/stale.py", in: helper.folder))
        XCTAssertTrue(FileManager.default.isExecutableFile(atPath: helper.folder.appendingPathComponent("atf").path))
        XCTAssertEqual(try readManifest(), ["atf", "src/ui.py"])
        XCTAssertEqual(try get(ManagedHelper.bundleInfo, in: helper.folder), try get(ManagedHelper.bundleInfo, in: helper.bundle))
        XCTAssertTrue(exists(ManagedHelper.marker, in: helper.folder))
        for path in protected { XCTAssertEqual(try get(path, in: helper.folder), path) }
    }

    func testUnchangedBundleDoesNoWorkButMissingFileRepairsIt() throws {
        try bundleInfo("one")
        try put("code", "src/ui.py", in: helper.bundle)
        try put("installer", "install.sh", in: helper.bundle)
        try install()
        let manifest = helper.folder.appendingPathComponent(ManagedHelper.manifest)
        let time = Date(timeIntervalSince1970: 1_600_000_000)
        try FileManager.default.setAttributes([.modificationDate: time], ofItemAtPath: manifest.path)
        try put("edited", "src/ui.py", in: helper.folder)
        try install()
        XCTAssertEqual(try FileManager.default.attributesOfItem(atPath: manifest.path)[.modificationDate] as? Date, time)
        XCTAssertEqual(try get("src/ui.py", in: helper.folder), "edited")

        try FileManager.default.removeItem(at: helper.folder.appendingPathComponent("install.sh"))
        try install()
        XCTAssertEqual(try get("install.sh", in: helper.folder), "installer")
        XCTAssertEqual(try get("src/ui.py", in: helper.folder), "code")
    }

    func testInterruptedSyncRestartsWithNewerBundleEvenIfOldManifestWasNotCommitted() throws {
        try bundleInfo("one")
        try put("one", "src/ui.py", in: helper.bundle)
        try install()
        // The interrupted update installed code and metadata but had yet to commit its manifest.
        try put("two", "src/ui.py", in: helper.folder)
        try put("partial update", "src/partial.py", in: helper.folder)
        try put("local", "src/local.py", in: helper.folder)
        try put("[\"src/ui.py\",\"src/partial.py\"]", ManagedHelper.pending, in: helper.folder)
        try bundleInfo("three")
        try put(try get(ManagedHelper.bundleInfo, in: helper.bundle), ManagedHelper.bundleInfo, in: helper.folder)
        try put("three", "src/ui.py", in: helper.bundle)
        try install()
        XCTAssertEqual(try readManifest(), ["src/ui.py"])
        XCTAssertEqual(try get("src/ui.py", in: helper.folder), "three")
        XCTAssertEqual(try get("src/local.py", in: helper.folder), "local")
        XCTAssertFalse(exists("src/partial.py", in: helper.folder))
        XCTAssertFalse(exists(ManagedHelper.pending, in: helper.folder))
    }

    func testSwitchesBetweenOwnedFilesAndDirectories() throws {
        try bundleInfo("one")
        try put("one", "src/a", in: helper.bundle)
        try put("one", "src/b/nested/code", in: helper.bundle)
        try install()
        try FileManager.default.removeItem(at: helper.bundle.appendingPathComponent("src"))
        try put("two", "src/a/code", in: helper.bundle)
        try put("two", "src/b", in: helper.bundle)
        try bundleInfo("two")
        try install()
        XCTAssertEqual(try get("src/a/code", in: helper.folder), "two")
        XCTAssertEqual(try get("src/b", in: helper.folder), "two")
    }

    func testRefusesEscapingAndProtectedManifestPathsAndUnownedFiles() throws {
        try bundleInfo("one")
        try put("bundle", "src/ui.py", in: helper.bundle)
        try put("outside", "outside.txt", in: root)
        try put("records", "data/trust.yaml", in: helper.folder)
        for paths in [["../../outside.txt"], ["/outside.txt"], ["src/../outside.txt"], ["C:\\outside.txt"], ["DATA/trust.yaml"]] {
            let bytes = try JSONEncoder().encode(paths)
            try put(String(decoding: bytes, as: UTF8.self), ManagedHelper.manifest, in: helper.folder)
            XCTAssertThrowsError(try helper.prepare { [] }, "\(paths)")
            XCTAssertFalse(exists(ManagedHelper.pending, in: helper.folder))
        }
        try put("[]", ManagedHelper.manifest, in: helper.folder)
        try put("local", "src/ui.py", in: helper.folder)
        XCTAssertThrowsError(try helper.prepare { [] })
        XCTAssertEqual(try get("src/ui.py", in: helper.folder), "local")
        XCTAssertEqual(try get("outside.txt", in: root), "outside")
        XCTAssertEqual(try get("data/trust.yaml", in: helper.folder), "records")
    }

    func testRefusesSymlinkInManagedPathBeforeCopying() throws {
        try bundleInfo("one")
        try put("bundle", "src/ui.py", in: helper.bundle)
        try put("outside", "outside/ui.py", in: root)
        try FileManager.default.createDirectory(at: helper.folder, withIntermediateDirectories: true)
        try FileManager.default.createSymbolicLink(at: helper.folder.appendingPathComponent("src"),
                                                   withDestinationURL: root.appendingPathComponent("outside"))
        XCTAssertThrowsError(try helper.prepare { [] })
        XCTAssertFalse(exists(ManagedHelper.pending, in: helper.folder))
        XCTAssertEqual(try get("outside/ui.py", in: root), "outside")
    }

    func testMigrationCopiesOnlyRecordsSkipsExistingAndRunsOnce() throws {
        try bundleInfo("one")
        try put("code", "src/ui.py", in: helper.bundle)
        let old = root.appendingPathComponent("Old")
        let paths = ["data/trust.yaml", "data/inventory", "forms/one.pdf", "out/log", ".browser-profile/preferences"]
        let skipped = [".venv/bin/python", ".uv/bin/uv", "files/another.pdf", "src/ui.py"]
        for path in paths + skipped { try put(path, path, in: old) }
        try put("existing", "forms/one.pdf", in: helper.folder)
        XCTAssertEqual(try helper.prepare { [old] }?.path, old.path)
        for path in paths {
            XCTAssertEqual(try get(path, in: helper.folder), path == "forms/one.pdf" ? "existing" : path)
        }
        for path in skipped.dropLast() { XCTAssertFalse(exists(path, in: helper.folder)) }
        XCTAssertEqual(try get("src/ui.py", in: helper.folder), "code")
        for path in paths + skipped { XCTAssertEqual(try get(path, in: old), path) }
        try FileManager.default.removeItem(at: helper.folder.appendingPathComponent("data/trust.yaml"))
        XCTAssertNil(try helper.prepare { XCTFail("Migration must not look for another source"); return [old] })
        XCTAssertFalse(exists("data/trust.yaml", in: helper.folder))
    }

    func testMigrationResumesAfterTrustWasCopied() throws {
        try bundleInfo("one")
        let old = root.appendingPathComponent("Old")
        try put("original", "data/trust.yaml", in: old)
        try put("remaining", "out/log", in: old)
        try put("first copy", "data/trust.yaml", in: helper.folder)
        let encodedPath = try JSONEncoder().encode(old.path)
        try put(String(decoding: encodedPath, as: UTF8.self), ".nfa-desk-migration-pending", in: helper.folder)
        XCTAssertEqual(try helper.prepare { [] }?.path, old.path)
        XCTAssertEqual(try get("data/trust.yaml", in: helper.folder), "first copy")
        XCTAssertEqual(try get("out/log", in: helper.folder), "remaining")
        XCTAssertNil(try helper.prepare { [old] })
    }

    func testDevDiscoveryStillUsesOverrideSavedFolderAndSiblingWithoutBundle() throws {
        let directory = root.appendingPathComponent("App")
        let sibling = directory.appendingPathComponent("eforms-form1")
        let saved = root.appendingPathComponent("Saved")
        let override = root.appendingPathComponent("Override")
        for workspace in [sibling, saved, override] {
            for path in ["src/ui.py", "src/atf.py", "install.sh", "requirements.txt"] { try put("", path, in: workspace) }
        }
        XCTAssertFalse(helper.isBundled)
        try put("local helper", "src/ui.py", in: helper.bundle)
        XCTAssertFalse(helper.isBundled)
        XCTAssertEqual(WorkspaceDiscovery.find(override: override.path, saved: saved.path, directory: directory)?.path, override.path)
        XCTAssertEqual(WorkspaceDiscovery.find(override: nil, saved: saved.path, directory: directory)?.path, saved.path)
        XCTAssertEqual(WorkspaceDiscovery.find(override: nil, saved: nil, directory: directory)?.path, sibling.path)
        XCTAssertFalse(FileManager.default.fileExists(atPath: helper.folder.path))
    }

    private func install() throws { XCTAssertNil(try helper.prepare { [] }) }

    private func bundleInfo(_ version: String) throws {
        try put("{\"helperCommit\":\"commit\",\"appVersion\":\"\(version)\"}", ManagedHelper.bundleInfo, in: helper.bundle)
    }

    @discardableResult private func put(_ text: String, _ path: String, in directory: URL) throws -> URL {
        let file = directory.appendingPathComponent(path)
        try FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        try Data(text.utf8).write(to: file)
        return file
    }

    private func get(_ path: String, in directory: URL) throws -> String {
        try String(contentsOf: directory.appendingPathComponent(path), encoding: .utf8)
    }

    private func exists(_ path: String, in directory: URL) -> Bool {
        FileManager.default.fileExists(atPath: directory.appendingPathComponent(path).path)
    }

    private func readManifest() throws -> [String] {
        try JSONDecoder().decode([String].self, from: Data(contentsOf: helper.folder.appendingPathComponent(ManagedHelper.manifest)))
    }
}
