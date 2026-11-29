"""The Mac app's filing job (Resources/filing.py): checks, stamping and the event stream, browser faked."""
import importlib.util
from pathlib import Path
import io
import json

import pytest

from helper_conftest import atf, queue
import ui

spec = importlib.util.spec_from_file_location("mac_filing", Path(__file__).resolve().parents[2] / "Resources" / "filing.py")
filing = importlib.util.module_from_spec(spec)
spec.loader.exec_module(filing)


@pytest.fixture
def events(monkeypatch):
    out = io.StringIO()
    monkeypatch.setattr(filing, "OUT", out)
    return lambda: [json.loads(x) for x in out.getvalue().splitlines()]


def test_question_kinds():
    assert filing.question_kind("Continue anyway? [y/N] ") == "yesno"
    assert filing.question_kind("Press Enter to log out and close the browser... ") == "continue"
    assert filing.question_kind("Type the number of the matching one, another spelling, or q: ") == "text"


def test_unconfirmed_or_filed_rows_never_reach_the_browser(configured, events, monkeypatch):
    queue(("S1", "9"), ("S2", "9", "filed", "123"))
    monkeypatch.setattr(atf, "file_rows", lambda *a: pytest.fail("browser opened"))
    with pytest.raises(SystemExit):
        filing.run(atf, ui, {"serials": ["S1"], "ssn": False})
    with pytest.raises(SystemExit, match="S2 is filed"):
        filing.run(atf, ui, {"serials": ["S2"], "confirmed": True})


def test_batch_stamps_files_and_reports_the_result(configured, events, monkeypatch):
    queue(("S1", "9"), ("S2", "22"))
    seen = {}

    def fake_file_rows(rows, todo, opts):
        seen.update(todo=todo, skip_ssn=opts.skip_ssn, submit=opts.submit)
        atf.emit("row", "row", serial="S1", caliber="9")
        assert atf.ask("Press Enter to log out and close the browser... ") == ""
        rows[todo[0]].update(status="filed", application_number="555")
        atf.save_rows(rows)

    monkeypatch.setattr(atf, "file_rows", fake_file_rows)
    monkeypatch.setattr(filing, "_read", lambda: {"id": 1, "value": ""})
    monkeypatch.setattr(atf, "cleo_packet_after_batch", lambda *a: False)
    monkeypatch.setattr(atf, "emit", filing.emit)
    monkeypatch.setattr(atf, "ask", filing.ask)
    filing.run(atf, ui, {"serials": ["S1", "S2"], "ssn": True, "confirmed": True})
    assert seen == {"todo": [0, 1], "skip_ssn": False, "submit": True}
    ev = events()
    assert [e["name"] for e in ev if e["t"] == "phase"] == ["check", "stamp", "browser", "result"]
    assert [e["serial"] for e in ev if e["t"] == "stamped"] == ["S1", "S2"]
    assert any(e["t"] == "question" and e["kind"] == "continue" for e in ev)
    res = next(e for e in ev if e["t"] == "result")
    assert {(i["serial"], i["status"]) for i in res["items"]} == {("S1", "filed"), ("S2", "")}
    assert {i["serial"]: i["submitted"] for i in res["items"]} == {"S1": True, "S2": False}
    assert res["cleo_later"] == 1
    assert (atf.OUT / "5320.23_S1.pdf").exists()


@pytest.mark.parametrize("automatic_packets", [True, False])
def test_failed_forced_refile_is_history_and_makes_no_packet(configured, events, monkeypatch, automatic_packets):
    queue(("S1", "9", "filed", "OLD123"))

    def fake_file_rows(rows, todo, opts):
        assert opts.force and opts.submit
        raise RuntimeError("read-back failed")

    monkeypatch.setattr(atf, "file_rows", fake_file_rows)
    monkeypatch.setattr(atf, "cleo_packet_after_batch", lambda: automatic_packets)
    monkeypatch.setattr(atf, "cleo_packets", lambda *a: pytest.fail("packet made for a failed attempt"))
    with pytest.raises(RuntimeError, match="read-back failed"):
        filing.run(atf, ui, {"serials": ["S1"], "force": True, "confirmed": True})
    res = next(e for e in events() if e["t"] == "result")
    assert res["items"] == [{"serial": "S1", "status": "filed", "application_number": "OLD123", "submitted": False}]
    assert res["packets"] == [] and res["cleo_later"] == 0


@pytest.mark.parametrize("automatic_packets", [True, False])
def test_successful_forced_refile_uses_new_number_for_packets(configured, events, monkeypatch, automatic_packets):
    queue(("S1", "9", "filed", "OLD123"), ("S2", "22", "filed", "OTHER123"))
    packet_calls = []

    def fake_file_rows(rows, todo, opts):
        assert opts.force and opts.submit
        rows[todo[0]].update(status="filed", application_number="NEW456")
        atf.save_rows(rows)

    def fake_packets(serials):
        packet_calls.append(serials)
        return [(1, atf.OUT / "cleo.pdf", 1, [])]

    monkeypatch.setattr(atf, "file_rows", fake_file_rows)
    monkeypatch.setattr(atf, "cleo_packet_after_batch", lambda: automatic_packets)
    monkeypatch.setattr(atf, "cleo_packets", fake_packets)
    filing.run(atf, ui, {"serials": ["S1"], "force": True, "confirmed": True})
    res = next(e for e in events() if e["t"] == "result")
    assert res["items"] == [{"serial": "S1", "status": "filed", "application_number": "NEW456", "submitted": True}]
    assert packet_calls == ([["S1"]] if automatic_packets else [])
    assert len(res["packets"]) == (1 if automatic_packets else 0)
    assert res["cleo_later"] == (0 if automatic_packets else 2)  # every filed form still without a packet: S1 and S2


def test_practice_never_submits(configured, events, monkeypatch):
    queue(("S1", "9"))
    seen = {}
    monkeypatch.setattr(atf, "file_rows", lambda rows, todo, opts: seen.update(todo=todo, submit=opts.submit))
    filing.practice(atf, ui, {"serial": "s1", "confirmed": True})
    assert seen == {"todo": [0], "submit": False}
    assert atf.load_rows()[0]["status"] == ""


def test_approvals_report_with_nothing_found(configured, events, monkeypatch):
    queue(("S1", "9", "filed", "123"))
    monkeypatch.setattr(atf, "fetch_approved", lambda others, in_process: ([], []))
    monkeypatch.setattr(atf, "read_approved", lambda found: ([], []))
    filing.approvals(atf, ui, {"confirmed": True})
    rep = next(e for e in events() if e["t"] == "approvals")
    assert rep["total"] == 0 and rep["waiting"] == ["S1"] and rep["alerts"] == []


def test_unknown_job_is_refused(configured, events, monkeypatch):
    monkeypatch.setattr(filing, "_read", lambda: {"job": "nope"})
    monkeypatch.setattr(filing.sys, "path", list(filing.sys.path))
    monkeypatch.setattr(filing.sys, "stdout", filing.sys.stdout)  # main() points it at stderr
    monkeypatch.chdir(atf.ROOT)
    filing.main(["filing.py", str(atf.ROOT)])
    assert events()[-1] == {"t": "error", "message": "Unknown job"}
