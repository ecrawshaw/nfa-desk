"""Tests for the Mac app's engine calls (macos/Resources/engine.py) on invented records in a temp copy of the helper.

Run: .venv/bin/python -m pytest -q macos/Tests/test_engine_api.py
"""
import csv
import json
import shutil
import subprocess
import sys
from pathlib import Path

import pytest

HERE = Path(__file__).resolve().parent
from helper_path import HELPER as REPO  # noqa: E402
ENGINE = HERE.parent / "Resources" / "engine.py"
COLS = ["caliber", "serial_number", "overall_length", "status", "application_number", "filed_date", "approved_date",
        "eform_id", "control_number", "conditions", "built", "design"]
ROWS = [
    {"caliber": "22", "serial_number": "T101", "overall_length": "6.5", "status": "approved", "approved_date": "03/02/2026",
     "filed_date": "01/05/2026"},
    {"caliber": "30", "serial_number": "T102", "overall_length": "7.5", "status": "filed", "filed_date": "10/10/2026"},
    {"caliber": "30", "serial_number": "T103", "overall_length": "7.5", "status": ""},
]


@pytest.fixture
def root(tmp_path):
    for name in ("src", "config", "presets"):
        shutil.copytree(REPO / name, tmp_path / name, ignore=shutil.ignore_patterns("__pycache__"))
    for name in ("data", "out", "forms"):
        (tmp_path / name).mkdir()
    shutil.copy(REPO / "examples" / "trust.example.yaml", tmp_path / "data" / "trust.yaml")
    with (tmp_path / "data" / "trust.yaml").open("a", encoding="utf-8") as f:
        f.write("\nupdate_check: false\n")
    with (tmp_path / "data" / "suppressors.csv").open("w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, fieldnames=COLS)
        w.writeheader()
        for r in ROWS:
            w.writerow({c: r.get(c, "") for c in COLS})
    return tmp_path


def call(root, method, params=None):
    proc = subprocess.run([sys.executable, str(ENGINE), str(root), method], input=json.dumps(params or {}),
                          capture_output=True, text=True, encoding="utf-8", timeout=60)
    assert proc.returncode == 0, proc.stderr
    return json.loads(proc.stdout.strip().splitlines()[-1])


def rows(root):
    with (root / "data" / "suppressors.csv").open(newline="", encoding="utf-8-sig") as f:
        return list(csv.DictReader(f))


def test_add_defaults_follow_the_last_suppressor(root):
    assert call(root, "add_defaults")["result"] == {"serial": "T104", "caliber": "30", "length": "7.5"}


def test_add_preview_and_add_a_run(root):
    preview = call(root, "add_preview", {"count": 3, "serial": "T104", "caliber": "30", "length": "7.5"})["result"]
    assert preview == {"serials": ["T104", "T105", "T106"], "problems": []}
    assert call(root, "add", {"count": 3, "serial": "T104", "caliber": "30", "length": "7.5"})["result"]["added"] == \
        ["T104", "T105", "T106"]
    assert [r["serial_number"] for r in rows(root)][-3:] == ["T104", "T105", "T106"]
    assert all(r["status"] == "" for r in rows(root)[-3:])


def test_add_refuses_clashes_and_bad_input_and_saves_nothing(root):
    before = rows(root)
    p = call(root, "add_preview", {"count": 2, "serial": "T102", "caliber": "", "length": "abc"})["result"]
    assert any("Already in your list: T102, T103" in x for x in p["problems"])
    assert "Enter a caliber" in p["problems"]
    assert any(x.startswith("Overall length") for x in p["problems"])
    answer = call(root, "add", {"count": 2, "serial": "T102", "caliber": "", "length": "abc"})
    assert answer["ok"] is False and "Already in your list" in answer["error"]
    assert rows(root) == before


def test_several_need_a_number_to_count_up_from(root):
    p = call(root, "add_preview", {"count": 2, "serial": "ABC", "caliber": "30", "length": "7"})["result"]
    assert "To add several, the serial needs a number to count up from" in p["problems"]


def test_edit_and_remove_only_queued(root):
    assert call(root, "edit", {"serial": "T103", "changes": {"caliber": "9mm", "overall_length": "8"}})["ok"]
    r = [x for x in rows(root) if x["serial_number"] == "T103"][0]
    assert (r["caliber"], r["overall_length"]) == ("9mm", "8")
    locked = call(root, "edit", {"serial": "T101", "changes": {"caliber": "45"}})
    assert locked["ok"] is False and "only queued" in locked["error"]
    clash = call(root, "edit", {"serial": "T103", "changes": {"serial_number": "t101"}})
    assert clash["ok"] is False and "already in the list" in clash["error"]
    assert call(root, "remove", {"serial": "T103"})["ok"]
    assert "T103" not in [x["serial_number"] for x in rows(root)]
    assert call(root, "remove", {"serial": "T102"})["ok"] is False


def test_builds_only_for_approved(root):
    assert call(root, "set_built", {"serial": "T101", "design": "Rimfire can"})["ok"]
    r = [x for x in rows(root) if x["serial_number"] == "T101"][0]
    assert (r["built"], r["design"]) == ("yes", "Rimfire can")
    assert call(root, "set_built", {"serial": "T102", "design": "x"})["ok"] is False
    assert call(root, "clear_built", {"serial": "T101"})["ok"]
    assert [x for x in rows(root) if x["serial_number"] == "T101"][0]["built"] == ""


def test_check_setup_and_overview_shapes(root):
    checks = call(root, "check_setup")["result"]
    assert checks and {"level", "label", "detail"} <= set(checks[0])
    assert all(c["level"] in ("ok", "warn", "fail") for c in checks)
    o = call(root, "overview")["result"]
    assert o["configured"] is True and o["server"] is False and o["problems"]


def test_unknown_method_is_an_error_answer(root):
    assert call(root, "file_everything") == {"ok": False, "error": "unknown method file_everything"}


def test_presets_preview_and_add_queue_rows_with_the_preset_model(root):
    got = call(root, "presets")["result"]
    ex1 = next(p for p in got["presets"] if p["id"] == "ex1")
    assert {v["id"] for v in ex1["variants"]} >= {"9mm-3416", "556-ftn"}
    params = {"preset": "ex1", "serial": "T200", "model_mode": "keep",
              "picks": [{"variant": "556-ftn", "count": 2}, {"variant": "9mm-3416", "count": 1, "caliber": "30"}]}
    prev = call(root, "preset_preview", params)["result"]
    assert prev["problems"] == []
    assert [(r["serial_number"], r["caliber"], r["model"]) for r in prev["rows"]] == [
        ("T200", "5.56", "EX1 556 FTN"), ("T201", "5.56", "EX1 556 FTN"), ("T202", "30", "EX1 9MM")]
    assert call(root, "preset_add", params)["result"]["added"] == ["T200", "T201", "T202"]
    with (root / "data" / "suppressors.csv").open(encoding="utf-8") as f:
        saved = {r["serial_number"]: r for r in csv.DictReader(f)}
    assert saved["T202"]["model"] == "EX1 9MM" and saved["T200"]["overall_length"] == "6.38"
    again = call(root, "preset_add", params)
    assert not again["ok"] and "Already in your list" in again["error"]


def test_file_plan_lists_items_and_refuses_filed_rows(root):
    plan = call(root, "file_plan", {"serials": ["T103"]})["result"]
    assert [i["serial"] for i in plan["items"]] == ["T103"]
    assert plan["items"][0]["model"]
    plan = call(root, "file_plan", {"serials": ["T102"]})["result"]
    assert any("T102 is filed" in p for p in plan["problems"])


def test_resolve_needs_a_pending_row(root):
    got = call(root, "resolve", {"serial": "T103", "filed": True, "number": "123"})
    assert not got["ok"] and "isn't pending" in got["error"]


def row_of(root, serial):
    return next(r for r in rows(root) if r["serial_number"] == serial)


def snapshot_of(root, serial):
    script = ENGINE.with_name("snapshot.py")
    proc = subprocess.run([sys.executable, str(script), str(root)], capture_output=True, text=True, encoding="utf-8", timeout=60)
    return next(i for i in json.loads(proc.stdout)["items"] if i["serial"] == serial)


@pytest.mark.parametrize("status", ["filed", "pending"])
def test_mark_approved_by_hand_and_undo(root, status):
    path = root / "data" / "suppressors.csv"
    path.write_text(path.read_text(encoding="utf-8").replace(",filed,", f",{status},"), encoding="utf-8")
    others = [r for r in rows(root) if r["serial_number"] != "T102"]
    assert call(root, "mark_approved", {"serial": "t102", "date": "10/12/2026"})["ok"]
    r = row_of(root, "T102")
    assert (r["status"], r["approved_date"], r["filed_date"]) == ("approved", "10/12/2026", "10/10/2026")
    assert [r for r in rows(root) if r["serial_number"] != "T102"] == others
    assert snapshot_of(root, "T102")["manual"] is True

    assert call(root, "set_built", {"serial": "T102", "design": "x"})["ok"]
    assert "clear that first" in call(root, "unmark_approved", {"serial": "T102"})["error"]
    assert call(root, "clear_built", {"serial": "T102"})["ok"]
    assert call(root, "unmark_approved", {"serial": "T102"})["ok"]
    r = row_of(root, "T102")
    assert (r["status"], r["approved_date"], r["filed_date"]) == ("filed", "", "10/10/2026")


def test_mark_approved_needs_no_date_but_refuses_a_bad_one(root):
    before = rows(root)
    for bad, why in (("last week", "MM/DD/YYYY"), ("01/01/2999", "future"), ("10/09/2026", "before it was filed")):
        assert why in call(root, "mark_approved", {"serial": "T102", "date": bad})["error"]
    for serial in ("T101", "T103"):  # approved already; never filed
        assert "only filed or pending" in call(root, "mark_approved", {"serial": serial})["error"]
    assert rows(root) == before
    assert call(root, "mark_approved", {"serial": "T102"})["ok"]
    assert (row_of(root, "T102")["status"], row_of(root, "T102")["approved_date"]) == ("approved", "")


def test_an_approval_from_eforms_cannot_be_undone(root):
    path = root / "data" / "suppressors.csv"
    saved = rows(root)
    saved[0]["control_number"] = "2026000001"
    with path.open("w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, fieldnames=COLS)
        w.writeheader()
        w.writerows(saved)
    assert "came from eForms" in call(root, "unmark_approved", {"serial": "T101"})["error"]
    assert snapshot_of(root, "T101")["manual"] is False
    assert row_of(root, "T101")["status"] == "approved"


def test_mark_approved_moves_an_sbr_and_a_later_check_leaves_one_row(root):
    cols = COLS + ["type", "model", "barrel_length"]
    with (root / "data" / "suppressors.csv").open("w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, fieldnames=cols)
        w.writeheader()
        w.writerow(dict.fromkeys(cols, "") | {"serial_number": "R1", "caliber": "5.56", "status": "filed", "overall_length": "28",
                                              "filed_date": "10/10/2026", "type": "SHORT BARRELED RIFLE", "model": "M4",
                                              "barrel_length": "10.5"})
    assert call(root, "mark_approved", {"serial": "R1", "date": "10/12/2026"})["ok"]
    assert rows(root) == []
    check = """
import sys
sys.path[:0] = [sys.argv[1] + "/src", sys.argv[2]]
import atf, filing
rec = dict(serial="R1", type="SHORT BARRELED RIFLE", approved=True, approval_date="10/12/2026", eform_id="555", caliber="5.56",
           model="M4", barrel_length="10.5", overall_length="28")
atf.record_sbrs([rec])
filing._drop_by_hand(atf, [rec])
print([(r["serial_number"], r["eform_id"], r["model"]) for r in atf.load_sbrs()])
"""
    proc = subprocess.run([sys.executable, "-c", check, str(root), str(ENGINE.parent)], capture_output=True, text=True,
                          cwd=root, timeout=60)
    assert proc.stdout.strip() == "[('R1', '555', 'M4')]", proc.stderr


def test_documents_catalog_is_read_only_and_stays_inside_out(tmp_path):
    import importlib.util
    from types import SimpleNamespace

    spec = importlib.util.spec_from_file_location("library_engine", ENGINE)
    engine = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(engine)
    out = tmp_path / "out"
    contents = {
        "approved/T101.pdf": b"approval",
        "5320.23_T101.pdf": b"responsible person copy",
        "cleo/CLEO packet 2026-11-29.pdf": b"packet",
        "inventory.xlsx": b"export",
        "cleo/form1_T101.pdf": b"form 1 copy",
        "ignored.bin": b"ignore",
    }
    for name, data in contents.items():
        path = out / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
    outside = tmp_path / "outside.pdf"
    outside.write_bytes(b"outside")
    (out / "linked.pdf").symlink_to(outside)
    engine.atf = SimpleNamespace(OUT=out)
    result = engine.documents({})
    files = {file["relative"]: file for file in result["files"]}
    assert result["folder"] == str(out.resolve())
    assert {name: file["group"] for name, file in files.items()} == {
        "approved/T101.pdf": "Approved PDFs",
        "5320.23_T101.pdf": "5320.23 copies",
        "cleo/CLEO packet 2026-11-29.pdf": "CLEO packets",
        "inventory.xlsx": "Exports",
        "cleo/form1_T101.pdf": "Other documents",
    }
    assert all(Path(file["path"]).is_relative_to(out) for file in files.values())
    assert all((out / name).read_bytes() == data for name, data in contents.items())
    engine.atf = SimpleNamespace(OUT=tmp_path / "missing")
    assert engine.documents({})["files"] == []
    assert not (tmp_path / "missing").exists()


def test_packet_serials_and_persistent_mailing_status(root):
    import pymupdf

    folder = root / "out" / "cleo"
    folder.mkdir()
    first = folder / "CLEO packet 2026-11-29 1200.pdf"
    second = first.with_suffix(".recipient.pdf")
    with pymupdf.open() as packet:
        packet.new_page().insert_text((40, 80), "This is notification that 2 applications to make")
        for serial in ("T101", "T103"):
            with pymupdf.open() as source:
                source.new_page().insert_text((40, 80), serial)
                source.save(folder / f"Form1_{serial}.cleo.pdf")
                packet.insert_pdf(source)
        packet.save(first)
    shutil.copy(first, second)

    def packets():
        files = call(root, "documents")["result"]["files"]
        return {file["name"]: file for file in files if file["group"] == "CLEO packets"}

    original = packets()[first.name]
    assert original["serials"] == ["T101", "T103"]
    for value in (True, False, True):
        assert call(root, "packet_mailed", {**original, "mailed": value})["ok"]
        result = packets()
        assert result[first.name]["mailed"] == value
        assert not result[second.name]["mailed"]
    with first.open("ab") as stream:
        stream.write(b"\n")
    assert not packets()[first.name]["mailed"]
    assert not call(root, "packet_mailed", {**original, "mailed": True})["ok"]


def test_preset_save_makes_your_own_preset_and_delete_removes_it(root):
    draft = {"name": "Test Can", "designer": "Someone", "variants": [
        {"label": "9mm, 1/2x28", "model": "test can 9", "overall_length": "6.5",
         "calibers": [{"value": "9", "label": "9mm Luger"}, {"value": "", "label": ""}]},
        {"label": "", "model": "", "overall_length": "", "calibers": []}]}
    got = call(root, "preset_save", {"preset": draft})["result"]
    assert got == {"saved": True, "id": "test-can", "problems": []}
    saved = (root / "data" / "presets" / "test-can.yaml").read_text(encoding="utf-8")
    assert "TEST CAN 9" in saved and "designer: Someone" in saved
    mine = next(p for p in call(root, "presets")["result"]["presets"] if p["id"] == "test-can")
    assert mine["origin"] == "yours" and not mine["shared"] and len(mine["variants"]) == 1
    assert mine["variants"][0]["calibers"] == [{"value": "9", "label": "9mm Luger"}]

    again = call(root, "preset_save", {"preset": draft})["result"]
    assert not again["saved"] and "already a preset called Test Can" in again["problems"][0]

    renamed = dict(draft, name="Test Can Mk2")
    assert call(root, "preset_save", {"preset": renamed, "replaces": "test-can"})["result"]["id"] == "test-can"
    assert len(list((root / "data" / "presets").glob("*.yaml"))) == 1

    assert call(root, "preset_delete", {"id": "test-can"})["result"] == {"deleted": "test-can", "shared": False}
    assert not (root / "data" / "presets" / "test-can.yaml").exists()
    assert call(root, "preset_delete", {"id": "ex1"})["error"] == "Only your own presets can be deleted"


def test_preset_save_checks_and_writes_nothing_on_a_problem(root):
    bad = {"name": "Bad", "variants": [{"label": "x", "model": "", "overall_length": "six", "calibers": []}]}
    got = call(root, "preset_save", {"preset": bad})["result"]
    assert not got["saved"]
    assert any(x.startswith("Model 1: model is missing") for x in got["problems"])
    assert any("overall_length" in x for x in got["problems"])
    assert call(root, "preset_save", {"preset": {"name": "", "variants": []}})["result"]["problems"] == [
        "Name: give the preset a name", "Add at least one model"]
    assert not (root / "data" / "presets").exists()


def test_editing_a_shared_preset_saves_your_copy_that_replaces_it(root):
    ex1 = next(p for p in call(root, "presets")["result"]["presets"] if p["id"] == "ex1")
    edit = {"name": "EX1 (mine)", "variants": ex1["variants"][:1]}
    assert call(root, "preset_save", {"preset": edit, "replaces": "ex1"})["result"]["saved"]
    mine = next(p for p in call(root, "presets")["result"]["presets"] if p["id"] == "ex1")
    assert mine["origin"] == "yours" and mine["shared"] and mine["name"] == "EX1 (mine)"
    assert call(root, "preset_delete", {"id": "ex1"})["result"]["shared"] is True
    back = next(p for p in call(root, "presets")["result"]["presets"] if p["id"] == "ex1")
    assert back["origin"] == "shared"


@pytest.mark.parametrize("layout", ["mac", "windows"])
def test_a_folder_without_the_builder_uses_the_bundled_one(root, tmp_path_factory, layout):
    # The original eforms-form1 has no build_5320 or presets ("Use my existing eforms-form1 folder…").
    for name in ("build_5320.py", "presets.py"):
        (root / "src" / name).unlink()
    assert "Use built-in helper" in call(root, "template_form", {"person": 1})["error"]  # nothing bundled: say what to do
    app = tmp_path_factory.mktemp("app")
    resources = app / "Resources"
    helper = (resources if layout == "mac" else app) / "helper"
    for name in ("src", "forms_blank", "presets"):
        shutil.copytree(REPO / name, helper / name, ignore=shutil.ignore_patterns("__pycache__"))
    resources.mkdir(exist_ok=True)
    engine = shutil.copy(ENGINE, resources / "engine.py")

    def ask(method, params=None):
        proc = subprocess.run([sys.executable, str(engine), str(root), method], input=json.dumps(params or {}),
                              capture_output=True, text=True, encoding="utf-8", timeout=60)
        return json.loads(proc.stdout.strip().splitlines()[-1])

    form = ask("template_form", {"person": 1})
    assert form["ok"] and form["result"]["groups"] and form["result"]["values"]["applicant_name"]  # the folder's Settings
    assert not list(app.rglob("__pycache__"))  # writing into the app would break its signature
    # Presets stay off: such a helper ignores a queued row's own model, so the Form 1 would carry the wrong one.
    assert "doesn't support presets" in ask("presets")["error"]
