"""Standalone tests using invented records only: python3 -m unittest discover -s macos/Tests."""
import csv
import importlib.util
import json
import tempfile
import unittest
from pathlib import Path

spec = importlib.util.spec_from_file_location("snapshot", Path(__file__).parents[1] / "Resources" / "snapshot.py")
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class SnapshotTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        (self.root / "data").mkdir()

    def write(self, relative, rows):
        path = self.root / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        with path.open("w", newline="", encoding="utf-8-sig") as stream:
            writer = csv.DictWriter(stream, fieldnames=list(rows[0]))
            writer.writeheader()
            writer.writerows(rows)

    def test_empty_workspace_is_read_only(self):
        before = list(self.root.rglob("*"))
        result = module.snapshot(self.root)
        self.assertEqual(result["items"], [])
        self.assertFalse(result["configured"])
        self.assertEqual(list(self.root.rglob("*")), before)

    def test_csv_bom_quotes_natural_order_and_older_columns(self):
        self.write("data/suppressors.csv", [
            {"serial_number": "DEMO10", "status": "filed", "design": 'Quoted, "design"'},
            {"serial_number": "DEMO2", "status": "", "design": "Two\nlines"}])
        items = module.snapshot(self.root)["items"]
        self.assertEqual([item["serial"] for item in items], ["DEMO2", "DEMO10"])
        self.assertEqual(items[0]["status"], "queued")
        self.assertEqual(items[1]["design"], 'Quoted, "design"')

    def test_index_pdf_and_duplicate_serials_have_distinct_ids(self):
        self.write("data/suppressors.csv", [{"serial_number": "DEMO1", "eform_id": "100", "status": "approved"}])
        self.write("data/sbrs.csv", [{"serial_number": "DEMO1", "eform_id": "200", "type": "SBR"}])
        self.write("out/approved/index.csv", [{"eform_id": "100", "file": "approval.pdf"}])
        (self.root / "out/approved/approval.pdf").write_bytes(b"fake PDF")
        items = module.snapshot(self.root)["items"]
        self.assertTrue(items[0]["pdf"].endswith("approval.pdf"))
        self.assertNotEqual(items[0]["id"], items[1]["id"])
        self.assertEqual(items[1]["status"], "approved")

    def test_pdf_paths_cannot_escape_approval_folder(self):
        self.write("data/suppressors.csv", [{"serial_number": "../../outside", "eform_id": "100"}])
        self.write("out/approved/index.csv", [{"eform_id": "100", "file": "../../outside.pdf"}])
        (self.root / "outside.pdf").write_bytes(b"private")
        self.assertEqual(module.snapshot(self.root)["items"][0]["pdf"], "")

    def test_server_uses_cache_without_replaying_outbox(self):
        (self.root / "data/server.yaml").write_text("configured: true")
        (self.root / "data/server_cache.json").write_text(json.dumps({
            "seen": "01/02/2026 12:00", "suppressors": [{"serial_number": "REMOTE1"}], "sbrs": []}))
        self.write("data/suppressors.csv", [{"serial_number": "STALE1"}])
        result = module.snapshot(self.root)
        self.assertTrue(result["remote"])
        self.assertEqual(result["seen"], "01/02/2026 12:00")
        self.assertEqual(result["items"][0]["serial"], "REMOTE1")

    def test_missing_server_cache_is_empty_instead_of_stale_local_data(self):
        (self.root / "data/server.yaml").write_text("configured: true")
        self.write("data/suppressors.csv", [{"serial_number": "STALE1"}])
        self.assertEqual(module.snapshot(self.root)["items"], [])


if __name__ == "__main__":
    unittest.main()
