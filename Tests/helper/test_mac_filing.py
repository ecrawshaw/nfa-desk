"""The Mac app's filing job (Resources/filing.py): checks, stamping and the event stream, browser faked."""
import importlib.util
from pathlib import Path
import io
import itertools
import json
import queue as queue_module
import threading
from types import SimpleNamespace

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
    monkeypatch.setattr(filing, "_ids", itertools.count(1))
    return lambda: [json.loads(x) for x in out.getvalue().splitlines()]


@pytest.fixture
def incoming(monkeypatch):
    messages = queue_module.Queue()
    monkeypatch.setattr(filing, "_input", messages)
    monkeypatch.setattr(filing, "_reader", object())  # these tests feed the queue without reading stdin
    monkeypatch.setattr(filing, "LOGIN_POLL_INTERVAL", 0)
    return lambda **msg: messages.put(json.dumps(msg))


class LoginPage:
    def __init__(self, logged_in_after=None, continue_succeeds=False, closed=False):
        self.context = SimpleNamespace(pages=[self])
        self.logged_in_after = logged_in_after
        self.continue_succeeds = continue_succeeds
        self.closed = closed
        self.polls = 0
        self.waits = []
        self.front = False
        self.owner = threading.get_ident()

    def get_by_text(self, text, exact):
        assert threading.get_ident() == self.owner
        assert text == "Log Out" and exact is False
        return SimpleNamespace(first=self)

    def count(self):
        assert threading.get_ident() == self.owner
        self.polls += 1
        if self.polls > 10:
            pytest.fail("login polling did not finish")
        if self.closed:
            raise RuntimeError("tab closed")
        return int(self.logged_in_after is not None and self.polls >= self.logged_in_after)

    def wait_for(self, **kwargs):
        assert threading.get_ident() == self.owner
        self.waits.append(kwargs)
        if not self.continue_succeeds:
            raise TimeoutError("not logged in")

    def bring_to_front(self):
        assert threading.get_ident() == self.owner
        self.front = True


@pytest.mark.parametrize("other_tab", [False, True])
def test_login_auto_continues_without_stdin_answer(events, incoming, other_tab):
    page = LoginPage()
    target = LoginPage(logged_in_after=3) if other_tab else page
    target.logged_in_after = 3
    page.context.pages = [page, LoginPage(closed=True)] + ([target] if other_tab else [])
    assert filing.wait_for_login(page, "Log in and wait for the eForms home page, then press Enter") is target
    assert target.polls == 3
    assert target.front is other_tab
    assert target.waits == []
    assert events() == [
        {"t": "question", "id": 1, "kind": "continue",
         "text": "Log in to eForms in the browser window, MFA included. "
                 "NFA Desk carries on by itself once your eForms home page shows."},
        {"t": "answered", "id": 1},
    ]


def test_login_q_stops(events, incoming):
    page = LoginPage()
    incoming(id=99, value="")  # answers for other questions are ignored
    incoming(id=1, value="q")
    with pytest.raises(SystemExit, match="Stopped before anything was done on eForms\\."):
        filing.wait_for_login(page, "Log in and wait for the eForms home page, then press Enter")
    assert [e["t"] for e in events()] == ["question"]
    assert page.waits == []


def test_login_continue_before_login_warns_and_asks_again(events, incoming):
    page = LoginPage(logged_in_after=3)
    incoming(id=1, value="")
    incoming(id=1, value="q")  # a late answer must not stop the new question
    assert filing.wait_for_login(page, "Log in and wait for the eForms home page, then press Enter") is page
    assert page.waits == [{"state": "attached", "timeout": 5000}]
    assert [e["t"] for e in events()] == ["question", "event", "question", "answered"]
    assert events()[1] == {
        "t": "event", "kind": "warn",
        "text": "The browser is not logged in to eForms yet. Finish logging in, MFA included; "
                "NFA Desk carries on once your eForms home page shows.",
    }
    assert events()[2]["id"] == 2
    assert events()[-1] == {"t": "answered", "id": 2}


def test_login_continue_rechecks_for_five_seconds(events, incoming):
    page = LoginPage(continue_succeeds=True)
    incoming(id=1, value="")
    assert filing.wait_for_login(page, "Log in and wait for the eForms home page, then press Enter") is page
    assert page.waits == [{"state": "attached", "timeout": 5000}]
    assert [e["t"] for e in events()] == ["question", "answered"]


def test_login_eof_interrupts(events, incoming):
    filing._input.put(filing._EOF)
    with pytest.raises(KeyboardInterrupt):
        filing.wait_for_login(LoginPage(), "Log in and wait for the eForms home page, then press Enter")


def test_one_daemon_reads_stdin_and_eof_interrupts(monkeypatch, incoming):
    monkeypatch.setattr(filing, "_reader", None)
    monkeypatch.setattr(filing.sys, "stdin", io.StringIO('{"id": 7, "value": "yes"}\n'))
    assert filing._read() == {"id": 7, "value": "yes"}
    reader = filing._reader
    assert reader.daemon
    for _ in range(2):
        with pytest.raises(KeyboardInterrupt):
            filing._read()
        assert filing._reader is reader
    reader.join(timeout=1)
    assert not reader.is_alive()


@pytest.mark.parametrize("prompt, kind, text", [
    (" Press Enter to continue... ", "continue", "click Continue to continue..."),
    ("Then pReSs EnTeR...", "continue", "Then click Continue..."),
    ("Press Enter? [y/N]", "yesno", "Press Enter? [y/N]"),
    ("Type a number or press Enter", "text", "Type a number or press Enter"),
])
def test_ask_rewords_only_continue_prompts(events, incoming, prompt, kind, text):
    incoming(id=99, value="ignored")
    incoming(id=1, value="")
    assert filing.ask(prompt) == ""
    assert events() == [{"t": "question", "id": 1, "kind": kind, "text": text}]


@pytest.mark.parametrize("job", ["file", "practice", "approvals", "cleo_packets"])
def test_main_installs_login_hook_for_every_job(configured, events, incoming, monkeypatch, job):
    helper = SimpleNamespace(_wait_for_login=lambda page, prompt: page)
    monkeypatch.setitem(filing.sys.modules, "atf", helper)
    monkeypatch.setattr(filing.sys, "path", list(filing.sys.path))
    monkeypatch.setattr(filing.sys, "stdout", filing.sys.stdout)
    monkeypatch.chdir(configured)
    page = LoginPage(logged_in_after=1)

    def fake_job(atf_module, ui_module, request):
        assert atf_module.emit is filing.emit
        assert atf_module.ask is filing.ask
        assert atf_module._wait_for_login(page, "Log in and wait for the eForms home page, then press Enter") is page

    monkeypatch.setitem(filing.JOBS, job, fake_job)
    incoming(job=job)
    filing.main(["filing.py", str(configured)])
    assert [e["t"] for e in events()] == ["question", "answered"]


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
    monkeypatch.setattr(atf, "_wait_for_login", atf._wait_for_login)
    monkeypatch.setattr(filing, "_read", lambda: {"job": "nope"})
    monkeypatch.setattr(filing.sys, "path", list(filing.sys.path))
    monkeypatch.setattr(filing.sys, "stdout", filing.sys.stdout)  # main() points it at stderr
    monkeypatch.chdir(atf.ROOT)
    filing.main(["filing.py", str(atf.ROOT)])
    assert events()[-1] == {"t": "error", "message": "Unknown job"}


def test_wait_for_login_keeps_helpers_wait_for_other_prompts():
    calls = []
    page = object()
    assert filing.wait_for_login(page, "Log in, open a NEW Form 1 ... Then press Enter",
                                 lambda p, prompt: calls.append(prompt) or p) is page
    assert calls == ["Log in, open a NEW Form 1 ... Then press Enter"]
