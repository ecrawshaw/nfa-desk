"""Tests for the Mac app's GUI bridge (macos/Resources/gui_bridge.py), on invented data only.

Run: .venv/bin/python -m pytest -q macos/Tests/test_gui_bridge.py
The end-to-end test copies src/ and config/ into a temp folder, so the menu runs there with an empty data/ folder:
the real records are never read or written.
"""
import importlib.util
import json
import os
import shutil
import subprocess
import sys
from pathlib import Path

import pytest

HERE = Path(__file__).resolve().parent
from helper_path import HELPER as REPO  # noqa: E402
BRIDGE = HERE.parent / "Resources" / "gui_bridge.py"

spec = importlib.util.spec_from_file_location("gui_bridge", BRIDGE)
bridge = importlib.util.module_from_spec(spec)
spec.loader.exec_module(bridge)


class FakeChannel(bridge.Channel):
    """Answers prompts from a list; records every event."""

    def __init__(self, answers):
        self.events, self.answers, self.last = [], list(answers), 0
        self.lock = __import__("threading").Lock()

    def send(self, **event):
        self.events.append(event)

    def ask(self, kind, message, **fields):
        self.last += 1
        self.send(t="ask", id=self.last, kind=kind, message=message, **fields)
        answer = self.answers.pop(0)
        if answer == "INTERRUPT":
            raise KeyboardInterrupt
        return answer

    def asks(self):
        return [e for e in self.events if e["t"] == "ask"]

    def text(self):
        return "".join(e["ansi"] for e in self.events if e["t"] == "out")


def q(answers):
    channel = FakeChannel(answers)
    return channel, bridge.make_questionary(channel)


def test_select_returns_value_and_sends_titles_default_and_disabled():
    channel, questionary = q([1])
    picked = questionary.select("What next?", choices=[
        questionary.Choice("File 2 queued items", "file"), questionary.Choice("Inventory", "inv"),
        questionary.Choice("Building one?", "build", disabled="none approved")], default="inv").ask()
    assert picked == "inv"
    ask = channel.asks()[0]
    assert ask["kind"] == "select" and ask["default_index"] == 1
    assert [c["title"] for c in ask["choices"]] == ["File 2 queued items", "Inventory", "Building one?"]
    assert ask["choices"][2]["disabled"] == "none approved" and ask["choices"][0]["disabled"] is None
    assert "What next?" in channel.text() and "Inventory" in channel.text()


def test_plain_string_choices_and_callable_values():
    def flow():
        return "ran"
    channel, questionary = q([0, 1])
    assert questionary.select("Pick", choices=["A", "B"]).ask() == "A"
    assert questionary.select("Pick", choices=[questionary.Choice("x", "x"), questionary.Choice("Run", flow)]).ask()() == "ran"


def test_choice_none_value_is_the_title_like_questionary():
    assert bridge.Choice("Settings", None).value == "Settings"


def test_disabled_choice_cannot_be_answered():
    channel, questionary = q([0])
    assert questionary.select("Pick", choices=[questionary.Choice("No", "n", disabled="locked")]).ask() is None


def test_text_validation_asks_again_with_the_message():
    channel, questionary = q(["13/45/2020", "01/02/2020"])

    def date(s):
        return s.count("/") == 2 and s.startswith("0") or "Use MM/DD/YYYY"
    assert questionary.text("Date of birth:", default="", validate=date).ask() == "01/02/2020"
    first, second = channel.asks()
    assert first["error"] is None and second["error"] == "Use MM/DD/YYYY"


def test_validator_returning_false_gets_a_generic_message():
    channel, questionary = q(["", "ok"])
    assert questionary.text("Name:", validate=lambda s: bool(s)).ask() == "ok"
    assert channel.asks()[1]["error"] == "Invalid input"


def test_confirm_default_and_deliberate_flag():
    channel, questionary = q([False, True])
    assert questionary.confirm("Open it now?", default=True).ask() is False
    assert questionary.confirm("Confirm and open the browser?", default=False, auto_enter=False).ask() is True
    a, b = channel.asks()
    assert a["default_bool"] is True and a["deliberate"] is False
    assert b["default_bool"] is False and b["deliberate"] is True


def test_checkbox_returns_values_of_ticked_indices():
    channel, questionary = q([[0, 2]])
    got = questionary.checkbox("File these:", choices=[questionary.Choice("A1", 0, checked=True),
                                                       questionary.Choice("A2", 1), questionary.Choice("A3", 2)]).ask()
    assert got == [0, 2]
    assert [c["checked"] for c in channel.asks()[0]["choices"]] == [True, False, False]


def test_path_and_autocomplete():
    channel, questionary = q(["/tmp/x.pdf", "OHIO"])
    assert questionary.path("Folder:", only_directories=True).ask() == "/tmp/x.pdf"
    assert questionary.autocomplete("State:", choices=["OHIO", "OREGON"], default="OH").ask() == "OHIO"
    p, a = channel.asks()
    assert p["kind"] == "path" and p["dirs"] is True
    assert a["kind"] == "autocomplete" and a["default_text"] == "OH" and [c["title"] for c in a["choices"]] == ["OHIO", "OREGON"]


def test_cancel_is_none_for_ask_and_keyboardinterrupt_for_unsafe_ask():
    channel, questionary = q([bridge.CANCEL, bridge.CANCEL, "INTERRUPT"])
    assert questionary.text("Name:").ask() is None
    with pytest.raises(KeyboardInterrupt):
        questionary.text("Name:").unsafe_ask()
    assert questionary.confirm("Sure?").ask() is None  # the app's Interrupt while a prompt is open


def test_unknown_questionary_function_names_the_bridge():
    _, questionary = q([])
    with pytest.raises(AttributeError, match="gui_bridge"):
        questionary.password("PIN")


def test_console_input_pause_status_clear_bell():
    channel = FakeChannel(["", "2", bridge.CANCEL])
    con = bridge.make_console(channel, 80)
    con.print("[green]✔[/] Saved")
    assert con.input("\n[dim]Press Enter to go back to the menu…[/] ") == ""
    assert con.input("  [bold yellow]›[/] Number of the right one, or q: ") == "2"
    with pytest.raises(KeyboardInterrupt):
        con.input("  › Log in, then press Enter: ")
    status = con.status("[cyan]Applicant[/]…")
    status.start()
    status.stop()
    con.clear()
    con.bell()
    kinds = [(e["kind"], e["message"]) for e in channel.asks()]
    assert kinds[0] == ("pause", "Press Enter to go back to the menu…")
    assert kinds[1] == ("input", "Number of the right one, or q:")
    assert [e.get("text") for e in channel.events if e["t"] == "status"] == ["Applicant…", None]
    assert any(e["t"] == "clear" for e in channel.events) and any(e["t"] == "bell" for e in channel.events)
    assert "\x1b[32m" in channel.text() and "Saved" in channel.text()  # 16-colour ANSI for the app to draw


@pytest.fixture
def copy_root(tmp_path):
    """The helper's code in a temp folder with empty records (atf.ROOT follows src/)."""
    for name in ("src", "config"):
        shutil.copytree(REPO / name, tmp_path / name, ignore=shutil.ignore_patterns("__pycache__"))
    for name in ("data", "out", "forms"):
        (tmp_path / name).mkdir()
    return tmp_path


def run_bridge(root, action, reply):
    """Runs the bridge like the Mac app; reply(event) -> answer dict or None. Returns (events, stderr, code)."""
    env = dict(os.environ, PYTHONIOENCODING="utf-8", EFORMS_GUI_COLUMNS="90")
    proc = subprocess.Popen([sys.executable, str(BRIDGE), str(root), action], stdin=subprocess.PIPE,
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, encoding="utf-8", env=env)
    events = []
    try:
        for line in proc.stdout:
            event = json.loads(line)
            events.append(event)
            if event["t"] == "ask":
                answer = reply(event)
                if answer is None:
                    break
                proc.stdin.write(json.dumps(dict(answer, id=event["id"])) + "\n")
                proc.stdin.flush()
        proc.stdin.close()
        code = proc.wait(timeout=30)
    finally:
        if proc.poll() is None:
            proc.kill()
    return events, proc.stderr.read(), code


def test_real_menu_first_run_wizard_prompts_and_cancel(copy_root):
    seen = []

    def reply(event):
        seen.append(event)
        return {"cancel": True}

    events, stderr, code = run_bridge(copy_root, "menu", reply)
    assert seen, f"no prompt came: {stderr}"
    assert seen[0]["kind"] in ("select", "confirm", "text", "path")
    assert seen[0]["message"]
    assert code == 1 and "Setup not completed." in stderr, stderr  # the wizard's own exit, as in the terminal
    assert "Traceback" not in stderr
    assert not any((copy_root / "data").iterdir())  # cancelling the wizard saves nothing


def test_a_refused_answer_is_offered_again_for_correcting():
    channel, questionary = q(["13/45/2020", "01/02/2020"])
    questionary.text("Date:", default="", validate=lambda s: s.startswith("0") or "Use MM/DD/YYYY").ask()
    assert channel.asks()[1]["default_text"] == "13/45/2020"


def test_progress_events_for_the_native_filing_panel_are_screenshot_safe():
    class Base:
        verbose = False

        def __init__(self):
            self.seen = []

        def emit(self, kind, text, **d):
            self.seen.append(kind)

    channel = FakeChannel([])
    p = bridge.make_progress(channel, Base, lambda n: f"…{str(n)[-4:]}")
    p.emit("row", "=== Row 1 ===", serial="A101", caliber="30")
    p.emit("section", "--- Applicant ---", name="Applicant")
    p.emit("step", "click #next")  # only shown when verbose
    p.emit("expect", "OK", label="Trust name", want="DOE FAMILY TRUST", got="DOE FAMILY TRUST", ok=True, private=True)
    p.emit("expect", "MISMATCH", label="Caliber", want="30", got="300", ok=False)
    p.emit("done", "SUBMITTED. Application number 123456789 logged", serial="A101", number="123456789")
    events = [e for e in channel.events if e["t"] == "filing"]
    assert [e["kind"] for e in events] == ["row", "section", "expect", "expect", "done"]
    assert events[0]["serial"] == "A101" and events[1]["name"] == "Applicant"
    assert events[2]["want"] == "(hidden)" and events[2]["got"] == "matches"
    assert events[3]["ok"] is False and events[3]["got"] == "300"
    assert events[4]["number"] == "…6789" and "123456789" not in json.dumps(events)
    assert p.seen == ["row", "section", "step", "expect", "expect", "done"]  # the transcript still gets everything
