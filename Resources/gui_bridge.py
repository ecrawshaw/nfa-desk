"""Run the helper's menu flows with native Mac prompts instead of a terminal.

ui.py and atf.py run unchanged. Before ui is imported, this script puts a stand-in `questionary` module in
sys.modules and, after, swaps ui.con for a rich Console that sends its output to the Mac app. Every prompt
(select, text, confirm, checkbox, path, autocomplete, the console's "press Enter" and the engine's ask()) becomes
an "ask" event; the app shows a native control and writes the answer back. Validation, defaults, confirmations
and cancel behave as in the terminal: a validator that refuses an answer asks again with its message, and Cancel
(or Interrupt) is Ctrl-C for that prompt.

Protocol, one JSON object per line:
  bridge -> app (the original stdout):
    {"t": "out", "ansi": str}          console / print() output, ANSI colours (16-colour)
    {"t": "status", "text": str|null}  spinner line on / off
    {"t": "clear"}                     screen cleared (the menu redraws its home screen)
    {"t": "bell"}                      attention, e.g. "Your turn in the browser"
    {"t": "ask", "id": int, "kind": "select|checkbox|confirm|text|path|autocomplete|input|pause",
     "message": str, "error": str|null, "choices": [{"title", "disabled", "checked"}],
     "default_index": int|null, "default_bool": bool, "default_text": str, "dirs": bool, "secret": bool}
  app -> bridge (stdin):
    {"id": int, "value": ...}  index (select), [index] (checkbox), bool (confirm), str (others)
    {"id": int, "cancel": true}

Anything that writes the raw stdout file descriptor (child processes) goes to stderr, which the app shows as
plain output. Standard library + rich only; keep it Python 3.9-compatible like the rest of the project.
"""
import io
import json
import os
import sys
import threading
import types
from pathlib import Path

CANCEL = object()


class Channel:
    def __init__(self, out, inp):
        self.out, self.inp, self.lock, self.last = out, inp, threading.Lock(), 0

    def send(self, **event):
        line = json.dumps(event, ensure_ascii=False)
        with self.lock:
            self.out.write(line + "\n")
            self.out.flush()

    def ask(self, kind, message, **fields):
        """Send one prompt and wait for its answer. KeyboardInterrupt (the app's Interrupt) passes through."""
        self.last += 1
        qid = self.last
        self.send(t="ask", id=qid, kind=kind, message=message, **fields)
        while True:
            line = self.inp.readline()
            if not line:  # the app went away: stop the flow the way Ctrl-C would
                raise KeyboardInterrupt
            try:
                reply = json.loads(line)
            except ValueError:
                continue
            if not isinstance(reply, dict) or reply.get("id") != qid:
                continue  # an answer to an older prompt
            return CANCEL if reply.get("cancel") else reply.get("value")

    def echo(self, message, answer):
        """The question and its answer in the transcript, as the terminal leaves them on screen."""
        self.send(t="out", ansi=f"\x1b[2m? {message}\x1b[0m \x1b[36m{answer}\x1b[0m\n")


class OutStream(io.TextIOBase):
    """print() and the console write here: each write is an "out" event, in order with the prompts."""

    encoding = "utf-8"

    def __init__(self, channel):
        super().__init__()
        self.channel = channel

    def writable(self):
        return True

    def write(self, text):
        if text:
            self.channel.send(t="out", ansi=str(text))
        return len(text)

    def isatty(self):
        return False


# ---------- Stand-in for questionary (only what ui.py uses) ----------

class Choice:
    def __init__(self, title, value=None, disabled=None, checked=False, shortcut_key=None, description=None, **_):
        self.title = title if isinstance(title, str) else "".join(str(part[1]) for part in title)
        self.value = self.title if value is None else value
        self.disabled, self.checked = disabled, bool(checked)

    @staticmethod
    def build(choice):
        return choice if isinstance(choice, Choice) else Choice(str(choice), choice)


class Separator(Choice):
    def __init__(self, line=None):
        super().__init__(line or "-" * 15, None, disabled=" ")


class Question:
    def __init__(self, channel, kind, message, payload, convert, show, validate=None):
        self.channel, self.kind, self.message = channel, kind, str(message).strip()
        self.payload, self.convert, self.show, self.validate = payload, convert, show, validate

    def unsafe_ask(self, patch_stdout=False, **_):
        error = None
        while True:
            answer = self.channel.ask(self.kind, self.message, error=error, **self.payload)
            if answer is CANCEL:
                raise KeyboardInterrupt
            value = self.convert(answer)
            if self.validate is not None:
                verdict = self.validate(value)
                if verdict is not True:
                    error = verdict if isinstance(verdict, str) and verdict else "Invalid input"
                    if "default_text" in self.payload:  # asked again with what was typed, to correct it
                        self.payload = dict(self.payload, default_text=str(answer))
                    continue
            self.channel.echo(self.message, self.show(value, answer))
            return value

    def ask(self, patch_stdout=False, **_):
        """Like questionary: Ctrl-C (Cancel / Interrupt) answers None."""
        try:
            return self.unsafe_ask()
        except KeyboardInterrupt:
            self.channel.send(t="out", ansi="\x1b[2mCancelled\x1b[0m\n")
            return None


def make_questionary(channel):
    def default_index(choices, default):
        if default is None:
            return None
        for i, c in enumerate(choices):
            if default is c or c.value == default or c.title == default:
                return i
        return None

    def choice_list(choices):
        return [{"title": c.title, "disabled": None if not c.disabled else str(c.disabled), "checked": c.checked}
                for c in choices]

    def pick(choices, i):
        c = choices[int(i)]
        if c.disabled:
            raise KeyboardInterrupt  # the app never offers it; treat a forged answer as a cancel
        return c.value

    def select(message, choices, default=None, **_):
        cs = [Choice.build(c) for c in choices]
        return Question(channel, "select", message, {"choices": choice_list(cs), "default_index": default_index(cs, default)},
                        lambda i: pick(cs, i), lambda v, i: cs[int(i)].title)

    def checkbox(message, choices, default=None, validate=None, **_):
        cs = [Choice.build(c) for c in choices]
        return Question(channel, "checkbox", message, {"choices": choice_list(cs)},
                        lambda picked: [pick(cs, i) for i in (picked or [])],
                        lambda v, picked: ", ".join(cs[int(i)].title for i in (picked or [])) or "(none)", validate)

    def confirm(message, default=True, auto_enter=True, **_):
        # auto_enter=False marks the questions that open the browser or re-file: the app shows no default answer there
        return Question(channel, "confirm", message, {"default_bool": bool(default), "deliberate": not auto_enter}, bool,
                        lambda v, a: "Yes" if v else "No")

    def text(message, default="", validate=None, **_):
        return Question(channel, "text", message, {"default_text": str(default or "")},
                        lambda a: "" if a is None else str(a), lambda v, a: v, validate)

    def path(message, default="", validate=None, only_directories=False, **_):
        return Question(channel, "path", message, {"default_text": str(default or ""), "dirs": bool(only_directories)},
                        lambda a: "" if a is None else str(a), lambda v, a: v, validate)

    def autocomplete(message, choices, default="", validate=None, **_):
        return Question(channel, "autocomplete", message,
                        {"default_text": str(default or ""), "choices": [{"title": str(c), "disabled": None,
                                                                          "checked": False} for c in choices]},
                        lambda a: "" if a is None else str(a), lambda v, a: v, validate)

    module = types.ModuleType("questionary")
    module.__doc__ = "Mac app stand-in for questionary (macos/Resources/gui_bridge.py)."
    module.Choice, module.Separator = Choice, Separator
    module.select, module.checkbox, module.confirm = select, checkbox, confirm
    module.text, module.path, module.autocomplete = text, path, autocomplete
    module.rawselect = select

    def missing(name):
        raise AttributeError(f"The Mac app's questionary stand-in has no {name}: add it to gui_bridge.py")
    module.__getattr__ = missing
    return module


# ---------- The console ----------

def make_console(channel, columns):
    from rich.console import Console
    from rich.text import Text

    def plain(prompt):
        if isinstance(prompt, str):
            try:
                return Text.from_markup(prompt).plain
            except Exception:
                return prompt
        return getattr(prompt, "plain", str(prompt))

    class Status:
        def __init__(self, text):
            self.text = plain(text)

        def start(self):
            channel.send(t="status", text=self.text)

        def stop(self):
            channel.send(t="status", text=None)

        def update(self, status=None, **_):
            if status is not None:
                self.text = plain(status)
                self.start()

        def __enter__(self):
            self.start()
            return self

        def __exit__(self, *exc):
            self.stop()

    class GuiConsole(Console):
        def input(self, prompt="", *, markup=True, emoji=True, password=False, stream=None):
            text = plain(prompt).strip().lstrip("›").strip()
            kind = "pause" if text.lower().startswith("press enter") else "input"
            answer = channel.ask(kind, text, secret=bool(password))
            if answer is CANCEL:
                raise KeyboardInterrupt
            answer = "" if answer is None else str(answer)
            if kind == "input":
                channel.echo(text, "•••" if password else (answer or "(Enter)"))
            return answer

        def clear(self, home=True):
            channel.send(t="clear")

        def bell(self):
            channel.send(t="bell")

        def status(self, status, **_):
            return Status(status)

    return GuiConsole(file=OutStream(channel), force_terminal=True, color_system="standard", width=columns,
                      highlight=False, legacy_windows=False, soft_wrap=False)


def make_progress(channel, base, short):
    """ui.Progress that also sends each engine event as {"t": "filing", ...} for the app's native progress panel
    (pages ticked off, read-back table, the code/PIN card). The transcript keeps the usual text. Screenshot-safe like
    the menu: private read-backs (the trust name) only say whether they match; application numbers as last 4."""

    class GuiProgress(base):
        def emit(self, kind, text, **d):
            event = {"t": "filing", "kind": kind, "text": str(text).strip("\n").strip("* ").strip()}
            if kind == "section":
                event["name"] = str(d.get("name", ""))
            elif kind == "row":
                event["serial"], event["caliber"] = str(d.get("serial", "")), str(d.get("caliber", ""))
            elif kind == "expect":
                private = bool(d.get("private"))
                event.update(label=str(d.get("label", "")), ok=bool(d.get("ok")),
                             want="(hidden)" if private else str(d.get("want", "")),
                             got=("matches" if d.get("ok") else "differs (see browser)") if private else str(d.get("got", "")))
            elif kind == "done":
                event["serial"], event["number"] = str(d.get("serial", "")), short(d.get("number"))
                event["text"] = ""  # the full text has the whole application number
            if kind != "step" or self.verbose:
                channel.send(**event)
            super().emit(kind, text, **d)

    return GuiProgress()


def main(argv):
    root, action = Path(argv[1]).resolve(), argv[2]
    proto = os.fdopen(os.dup(1), "w", encoding="utf-8", buffering=1)
    os.dup2(2, 1)  # raw writes to fd 1 (child processes) now reach the app's plain-output pipe
    stdin = sys.stdin
    if os.environ.get("NFADESK_STOP_FILE"):
        from stopwatch import Input, start
        start(os.environ["NFADESK_STOP_FILE"])
        stdin = Input(stdin)
    channel = Channel(proto, stdin)
    sys.stdout = OutStream(channel)
    columns = int(os.environ.get("EFORMS_GUI_COLUMNS") or 100)
    sys.modules["questionary"] = make_questionary(channel)

    os.chdir(root)
    sys.path.insert(0, str(root / "src"))
    import ui  # noqa: E402  (after the stand-in is in place)

    ui.con = make_console(channel, columns)
    ui.P = make_progress(channel, ui.Progress, ui.short)
    actions = {
        "file": ui.file_flow,
        "resolve": ui.resolve_flow,
        "menu": ui.menu,
        "settings": ui.settings_menu,
        "add": ui.add_flow,
        "approvals": ui.approvals_flow,
        "practice": ui.practice_flow,
        "check": ui.check_setup_flow,
        "export": ui.export_flow,
        "backup": ui.backup_flow,
    }
    if action not in actions:
        raise SystemExit("Unknown desktop action")
    try:
        if action != "menu":
            ui.atf.emit, ui.atf.ask = ui.P.emit, ui.P.ask
            if not (ui.atf.DATA / "trust.yaml").exists():
                ui.settings_flow(first=True)
        actions[action]()
    except KeyboardInterrupt:
        ui.P.finish()
        print("\nSession stopped.")
    except ui.Cancelled:
        ui.P.finish()
        print("\nCancelled: nothing saved.")


if __name__ == "__main__":
    main(sys.argv)
