"""Python tests for the app's helper scripts (Resources/*.py). They run against an eforms-form1 checkout (see
helper_path.py); without one, the tests that need it are skipped."""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from helper_path import HAVE_HELPER  # noqa: E402

collect_ignore_glob = [] if HAVE_HELPER else ["helper/*", "test_engine_api.py", "test_gui_bridge.py"]
