#!/bin/bash
# Makes a throwaway eforms-form1 copy with made-up records, for UI smoke runs on this Mac.
#   windows/tools/make-fixture.sh [helper] [dest]     (defaults: ../eforms-form1, $TMPDIR/nfa-fixture)
# Archive only the tracked code and fixtures the smoke run needs.
# Its .venv is linked, not copied. Launch the app with EFORMS_WORKSPACE=<dest>.
set -euo pipefail
here="$(cd "$(dirname "$0")/../.." && pwd)"
helper="$(cd "${1:-$here/../eforms-form1}" && pwd)"
dest="${2:-${TMPDIR:-/tmp}/nfa-fixture}"
case "$dest" in "$helper"|"$helper"/*) echo "dest must be outside the helper folder" >&2; exit 1;; esac
rm -rf "$dest"
mkdir -p "$dest"
git -C "$helper" archive HEAD -- src tests presets forms_blank requirements.txt install.sh install.cmd atf.cmd | tar -x -C "$dest"
ln -s "$helper/.venv" "$dest/.venv"
mkdir -p "$dest/data" "$dest/out" "$dest/forms" "$dest/files"
cp "$dest/tests/fixtures/fake_5320.pdf" "$dest/forms/5320.23.pdf"
cd "$dest"
"$helper/.venv/bin/python" - <<'PY'
import sys, yaml
from pathlib import Path
root = Path.cwd()
sys.path[:0] = [str(root / "src"), str(root / "tests")]
import atf, conftest
assert atf.DATA.resolve() == (root / "data").resolve(), atf.DATA
(atf.DATA / "trust.yaml").write_text(yaml.safe_dump(conftest.fake_settings(root), sort_keys=False), encoding="utf-8")
conftest.queue(("DEMO-001", "9"), ("DEMO-002", "22"), ("DEMO-003", "5.56"),
               ("DEMO-004", "9", "filed", "100000001"), ("DEMO-005", "30", "approved", "100000002"))
print("fixture ready:", root)
PY
