"""The Mac app's native Settings form (Resources/engine.py settings_*), in process on the sandbox."""
import importlib.util
from pathlib import Path

import pytest
import yaml

from helper_conftest import atf
import ui

spec = importlib.util.spec_from_file_location("mac_engine", Path(__file__).resolve().parents[2] / "Resources" / "engine.py")
engine = importlib.util.module_from_spec(spec)
spec.loader.exec_module(engine)


@pytest.fixture(autouse=True)
def wired(monkeypatch):
    monkeypatch.setattr(engine, "atf", atf)
    monkeypatch.setattr(engine, "ui", ui)


def saved():
    return yaml.safe_load((atf.DATA / "trust.yaml").read_text(encoding="utf-8"))


def test_get_then_save_unchanged_round_trips(configured):
    got = engine.settings_get({})
    assert got["exists"] and got["template"] and "Texas" in got["options"]["states"]
    before = saved()
    res = engine.settings_save({"settings": got["settings"]})
    assert res["problems"] == []
    after = saved()
    assert after["cleo"] == before["cleo"] and after["responsible_persons"][0]["dob"] == before["responsible_persons"][0]["dob"]


def test_a_bad_answer_saves_nothing(configured):
    t = engine.settings_get({})["settings"]
    before = (atf.DATA / "trust.yaml").read_text(encoding="utf-8")
    t["responsible_persons"][0]["dob"] = "1980-01-01"
    t["firearm"]["description"] = "X" * 150
    with pytest.raises(ValueError) as e:
        engine.settings_save({"settings": t})
    assert "date of birth" in str(e.value) and "Description" in str(e.value)
    assert (atf.DATA / "trust.yaml").read_text(encoding="utf-8") == before


def test_first_save_needs_the_disclaimer(sandbox):
    with pytest.raises(ValueError, match="disclaimer"):
        engine.settings_save({"settings": {}})


def test_individual_needs_every_question_answered(configured):
    t = engine.settings_get({})["settings"]
    t["applicant_type"] = "individual"
    t["individual"] = {"answers": {"11.A": "No"}}
    with pytest.raises(ValueError, match="Answer questions 11.B"):
        engine.settings_save({"settings": t})


# ---------- other engine calls that use the sandbox (SBR add, Advanced) ----------
from helper_conftest import TODAY, queue  # noqa: E402


def sbr(**kw):
    return dict({"type": "SHORT BARRELED RIFLE", "serial_number": "R1", "mfr_name": "Aero Precision",
                 "mfr_address": "Tacoma, WA", "model": "m4e1", "caliber": "5.56", "barrel_length": "10.5",
                 "overall_length": "30"}, **kw)


def test_nfa_add_checks_then_queues(configured):
    errs = engine.nfa_preview(sbr(caliber="MULTI", barrel_length="long"))["errors"]
    assert set(errs) == {"caliber", "barrel_length"}
    engine.nfa_add(sbr())
    r = atf.load_rows()[0]
    assert (r["type"], r["mfr_name"], r["model"], r["unit"]) == ("SHORT BARRELED RIFLE", "AERO PRECISION", "M4E1", "CALIBER")
    with pytest.raises(ValueError, match="already in the list"):
        engine.nfa_add(sbr())


def test_refile_lists_disapproved_first(configured):
    queue(("A1", "9", "filed", "111111111"), ("A2", "9", "disapproved", "222222222"), ("A3", "9"))
    assert [i["serial"] for i in engine.refile_candidates({})["items"]] == ["A2", "A1"]


def test_redate_and_preview(configured, monkeypatch):
    queue(("A1", "9"))
    res = engine.redate({"serial": "A1", "date": TODAY})
    assert res["problems"] == [] and any("A1" in w for w in res["written"])
    with pytest.raises(ValueError, match="MM/DD/YYYY"):
        engine.redate({"serial": "A1", "date": "2026-01-01"})
    monkeypatch.setattr(atf, "emit", atf.emit)  # preview swaps it; the sandbox restores it too
    lines = engine.preview({"serial": "A1"})["lines"]
    assert any("A1" in x["text"] for x in lines)


def test_backup_now(configured):
    queue(("A1", "9"))
    res = engine.backup_now({})
    assert res["error"] == "" and res["records"].startswith("records-")


def test_backup_folder_inside_the_helper_is_refused(configured):
    t = engine.settings_get({})["settings"]
    t["backup_folder"] = str(atf.ROOT)
    with pytest.raises(ValueError, match="Backup folder"):
        engine.settings_save({"settings": t})


def test_options_round_trip(configured, tmp_path):
    t = engine.settings_get({})["settings"]
    folder = tmp_path / "usb"
    folder.mkdir()
    t.update(icn_serial=False, cleo_packet_after_batch=False, backup_folder=str(folder))
    engine.settings_save({"settings": t})
    got = saved()
    assert got["icn_serial"] is False and got["backup_folder"] == str(folder)
    assert not atf.icn_is_serial(got) and not atf.cleo_packet_after_batch(got)


def test_cleo_copy_set_refuses_the_atf_copy_then_saves_and_removes(configured):
    from conftest import CLEO_FIXTURE, FIXTURE
    assert engine.cleo_copies({})["people"] == [{"person": 1, "who": "Your 5320.23", "set": False}]
    with pytest.raises(ValueError, match="ATF copy"):
        engine.cleo_copy_set({"person": 1, "path": str(FIXTURE)})
    assert not atf.cleo_template().exists()
    engine.cleo_copy_set({"person": 1, "path": str(CLEO_FIXTURE)})
    assert engine.cleo_copies({})["people"][0]["set"]
    engine.cleo_copy_remove({"person": 1})
    assert not atf.cleo_template().exists()


def test_draft_validation_uses_save_checks_and_never_writes(configured):
    before = {p: p.read_bytes() for folder in (atf.DATA, atf.FORMS, atf.OUT) for p in folder.rglob('*') if p.is_file()}
    t = engine.settings_get({})["settings"]
    t["responsible_persons"][0]["dob"] = "not a date"
    result = engine.settings_validate({"settings": t})
    assert result["errors"] == engine.settings_errors(t)
    assert any("date of birth" in e for e in result["errors"])
    assert {d["key"] for d in result["documents"]} >= {"files.eft", "files.photo", "template.0", "files.trust_document"}
    assert all(p.read_bytes() == content for p, content in before.items())
    assert set(before) == {p for folder in (atf.DATA, atf.FORMS, atf.OUT) for p in folder.rglob('*') if p.is_file()}


def test_draft_file_status_uses_setup_content_checks(configured, tmp_path):
    t = engine.settings_get({})["settings"]
    fake = tmp_path / "not-a-photo.jpg"
    fake.write_bytes(b"this is not a photo")
    t["files"]["photo"] = str(fake)
    result = engine.settings_validate({"settings": t})
    photo = next(d for d in result["documents"] if d["key"] == "files.photo")
    assert photo["level"] == "warn" and "doesn't look like" in photo["detail"]
    t["files"]["photo"] = ""
    result = engine.settings_validate({"settings": t})
    assert next(d for d in result["documents"] if d["key"] == "files.photo")["level"] == "missing"
    assert any("Photo" in e for e in result["errors"])


def test_draft_other_person_templates_are_checked_before_save(configured):
    t = engine.settings_get({})["settings"]
    t["responsible_persons"].append({})
    result = engine.settings_validate({"settings": t})
    assert any("Responsible person 2's 5320.23" in e for e in result["errors"])
    assert next(d for d in result["documents"] if d["key"] == "template.1")["level"] == "missing"
    result = engine.settings_validate({"settings": t, "copies": {"2": str(atf.FORMS / "5320.23.pdf")}})
    assert not any("Responsible person 2's 5320.23" in e for e in result["errors"])


def test_selected_template_is_test_stamped_before_it_can_replace_saved_template(configured, tmp_path):
    t = engine.settings_get({})["settings"]
    saved_template = (atf.FORMS / "5320.23.pdf").read_bytes()
    invalid = tmp_path / "invalid.pdf"
    invalid.write_bytes(b"%PDF invalid content")
    result = engine.settings_validate({"settings": t, "new_template": str(invalid)})
    template = next(d for d in result["documents"] if d["key"] == "template.0")
    assert template["level"] == "fail" and template["detail"]
    assert any("5320.23 template:" in e for e in result["errors"])
    assert (atf.FORMS / "5320.23.pdf").read_bytes() == saved_template


def test_template_builder_round_trip(configured, tmp_path):
    """template_form -> template_check -> template_build, then the built copies go in like chosen PDFs."""
    import pymupdf
    form = engine.template_form({"person": 1})
    assert form["values"]["applicant_name"] == "DOE FAMILY TRUST" and "ssn" not in form["values"]
    answers = {**form["values"], "applicant_street": "100 OAK ST", "applicant_city": "SPRINGFIELD", "applicant_state": "OH",
               "applicant_zip": "45501", "name": "JOHN Q DOE", "street": "100 OAK ST", "city": "SPRINGFIELD", "state": "OH",
               "zip": "45501", "ethnicity": "Not Hispanic or Latino", "upin": "No", "us_citizen": "Yes", "6m2": "N/A",
               "ssn": "000-00-0000",
               **{g["key"]: "No" for grp in form["groups"] for g in grp["fields"] if g["kind"] == "yesno" and g["key"].startswith("6")}}
    assert engine.template_check({"answers": {}})["problems"]
    assert engine.template_check({"answers": answers})["problems"] == []
    with pytest.raises(ValueError, match="Sign"):
        engine.template_build({"answers": answers, "signature": str(tmp_path / "none.png")})
    pix = pymupdf.Pixmap(pymupdf.csRGB, pymupdf.IRect(0, 0, 120, 30), 1)
    pix.clear_with(0)
    sig = tmp_path / "sig.png"
    pix.save(sig)
    built = engine.template_build({"answers": answers, "signature": str(sig)})
    assert "000-00-0000" not in str(built) and all(Path(x).is_file() for x in built["previews"])
    assert atf.read_template(built["atf"])["trust.name"] == "DOE FAMILY TRUST"
    engine.cleo_copy_set({"person": 1, "path": built["cleo"]})
    assert engine.cleo_copies({})["people"][0]["set"]
