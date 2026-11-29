"""Borrows eforms-form1's own test fixtures (tests/conftest.py), including its autouse `sandbox`: every test here
runs on a temp copy of the helper with invented records, never on real data/."""
import importlib.util
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from helper_path import HAVE_HELPER, HELPER  # noqa: E402

if HAVE_HELPER:  # else the root conftest skips this folder's tests
    sys.path[:0] = [str(HELPER / "tests"), str(HELPER / "src")]
    _spec = importlib.util.spec_from_file_location("helper_conftest", HELPER / "tests" / "conftest.py")
    helper_conftest = importlib.util.module_from_spec(_spec)
    sys.modules["helper_conftest"] = helper_conftest
    _spec.loader.exec_module(helper_conftest)

    from helper_conftest import *  # noqa: E402,F401,F403  (fixtures: sandbox (autouse), configured, ...)
