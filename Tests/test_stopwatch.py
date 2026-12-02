"""Stop-file and stdin tests without an eforms-form1 checkout."""
import json
import os
from pathlib import Path
import subprocess
import sys
import threading

import pytest

RESOURCES = Path(__file__).resolve().parents[1] / "Resources"


def run_until_ready(args, stop, ready, action, cwd=None, initial=None):
    env = dict(os.environ, NFADESK_STOP_FILE=str(stop), PYTHONPATH=str(RESOURCES),
               PYTHONUNBUFFERED="1", PYTHONIOENCODING="utf-8")
    with subprocess.Popen([sys.executable, *args], cwd=cwd, env=env, stdin=subprocess.PIPE,
                          stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, encoding="utf-8") as proc:
        try:
            if initial is not None:
                proc.stdin.write(initial + "\n")
                proc.stdin.flush()
            # Keep reading both pipes even if the test fails before a child exits.
            received, errors = [], []
            signal = threading.Event()

            def read_output():
                for line in proc.stdout:
                    received.append(line)
                    if ready in line:
                        signal.set()

            readers = [threading.Thread(target=read_output, daemon=True),
                       threading.Thread(target=lambda: errors.extend(proc.stderr), daemon=True)]
            for thread in readers:
                thread.start()
            assert signal.wait(8), f"child never reached its wait: {received!r} {errors!r}"
            action(proc)
            assert proc.wait(timeout=8) == 0
            for thread in readers:
                thread.join(timeout=2)
            assert not errors
            return received
        finally:
            if proc.poll() is None:
                proc.kill()


def test_stop_interrupts_main_once_and_runs_cleanup(tmp_path):
    stop = tmp_path / "stop"
    code = """
import os, time
from stopwatch import start
try:
    start(os.environ["NFADESK_STOP_FILE"])
    print("waiting")
    while True:
        time.sleep(0.05)
except KeyboardInterrupt:
    time.sleep(0.6)
    print("cleaned up")
"""
    lines = run_until_ready(["-c", code], stop, "waiting", lambda _: stop.touch())
    assert [line.strip() for line in lines] == ["waiting", "cleaned up"]


@pytest.mark.parametrize("close_input", [False, True], ids=["stop-file", "stdin-eof"])
def test_interrupts_a_filing_question_and_releases_the_helper(tmp_path, close_input):
    stop = tmp_path / "stop"
    # Replace the selected job with an in-memory fake that blocks at a protocol question.
    code = """
import sys, types
import filing
sys.modules["atf"] = types.SimpleNamespace(_wait_for_login=None)
sys.modules["ui"] = types.SimpleNamespace()
filing.JOBS["file"] = lambda *_: filing.ask("Press Enter to continue")
filing.main(["filing.py", sys.argv[1]])
"""
    lines = run_until_ready(["-c", code, str(tmp_path)], stop, '"t": "question"',
                            lambda proc: proc.stdin.close() if close_input else stop.touch(), initial="{}")
    assert json.loads(lines[-1]) == {"t": "error", "message": "Stopped. The browser was logged out and closed."}


@pytest.mark.parametrize("close_input", [False, True], ids=["stop-file", "stdin-eof"])
def test_interrupts_a_gui_bridge_question(tmp_path, close_input):
    stop = tmp_path / "stop"
    src = tmp_path / "src"
    src.mkdir()
    (src / "ui.py").write_text("""
class Progress:
    def finish(self):
        pass

def short(*args):
    return ""

class Cancelled(Exception):
    pass

def menu():
    con.input("Press Enter to continue")

file_flow = resolve_flow = settings_menu = add_flow = approvals_flow = practice_flow = check_setup_flow = export_flow = backup_flow = menu
""", encoding="utf-8")
    # Exercise Channel and main without needing the helper's rich dependency.
    code = """
import sys
import gui_bridge
gui_bridge.make_console = lambda channel, columns: type("Console", (), {
    "input": lambda self, text: channel.ask("pause", text),
})()
gui_bridge.make_progress = lambda channel, progress, short: progress()
gui_bridge.main(["gui_bridge.py", sys.argv[1], "menu"])
"""
    lines = run_until_ready(["-c", code, str(tmp_path)], stop, '"t": "ask"',
                            lambda proc: proc.stdin.close() if close_input else stop.touch())
    assert any("Session stopped." in json.loads(line).get("ansi", "") for line in lines)
