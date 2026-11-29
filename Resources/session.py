"""Run an existing interactive workflow inside the Mac app's pseudo-terminal."""
import os
import sys
from pathlib import Path

root = Path(sys.argv[1]).resolve()
os.chdir(root)
sys.path.insert(0, str(root / "src"))
import ui  # noqa: E402

actions = {
    "menu": ui.menu,
    "file": ui.file_flow,
    "resolve": ui.resolve_flow,
    "settings": ui.settings_menu,
    "add": ui.add_flow,
    "approvals": ui.approvals_flow,
    "practice": ui.practice_flow,
    "check": ui.check_setup_flow,
    "export": ui.export_flow,
    "backup": ui.backup_flow,
}

if __name__ == "__main__":
    try:
        action = sys.argv[2]
        if action not in actions:
            raise SystemExit("Unknown desktop action")
        if action != "menu":
            ui.atf.emit, ui.atf.ask = ui.P.emit, ui.P.ask
            if not (ui.atf.DATA / "trust.yaml").exists():
                ui.settings_flow(first=True)
        actions[action]()
    except KeyboardInterrupt:
        ui.P.finish()
        print("\nSession stopped.")
