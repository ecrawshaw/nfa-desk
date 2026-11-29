"""The app's native Update screen (Resources/engine.py update_info / update_apply), against eforms-form1's updater."""
from pathlib import Path

import pytest

from helper_conftest import atf, queue  # noqa: F401
import update
from test_update import NEXT, fake_zip, github, release_json, zip_app  # noqa: F401  (github is a fixture)
import ui


def _mac_engine():
    import importlib.util
    spec = importlib.util.spec_from_file_location("mac_engine_update", Path(__file__).resolve().parents[2] / "Resources" / "engine.py")
    eng = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(eng)
    eng.atf, eng.ui = atf, ui
    return eng


def test_mac_update_info_and_apply(configured, github):
    eng = _mac_engine()
    app = zip_app()
    github(release=release_json(), zip=fake_zip())
    info = eng.update_info({"force": True})
    assert info["newer"] and info["latest"] == NEXT and "a thing" in info["notes"] and info["blockers"] == []
    assert eng.update_apply({})["version"] == NEXT
    assert "new menu" in (app / "src" / "ui.py").read_text()


def test_mac_update_refuses_while_a_row_is_pending(configured, github):
    eng = _mac_engine()
    zip_app()
    queue(("S1", "9", "pending"))
    github(release=release_json(), zip=fake_zip())
    assert eng.update_info({"force": True})["blockers"]
    with pytest.raises(ValueError, match="Not now"):
        eng.update_apply({})
    assert "old menu" in (update.APP / "src" / "ui.py").read_text()
