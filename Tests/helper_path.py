"""Where the eforms-form1 checkout the Python tests run against lives: $EFORMS_HELPER, else ../eforms-form1 next to
this repo."""
import os
from pathlib import Path

HERE = Path(__file__).resolve().parent
RESOURCES = HERE.parent / "Resources"
HELPER = Path(os.environ.get("EFORMS_HELPER") or HERE.parents[1] / "eforms-form1").resolve()
HAVE_HELPER = (HELPER / "src" / "atf.py").is_file()
