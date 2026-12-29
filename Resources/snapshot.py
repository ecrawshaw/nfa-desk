"""Read-only desktop snapshot. Standard library only; never import the filing engine.

The desktop dashboard must not replay a server outbox, backfill dates, run backups,
or open the portal just because its window is visible.
"""
import csv
import json
import re
import sys
from pathlib import Path


def read_csv(path):
    if not path.exists():
        return []
    with path.open(newline="", encoding="utf-8-sig") as stream:
        return [{key: (value or "").strip() for key, value in row.items() if key}
                for row in csv.DictReader(stream)]


def snapshot(root):
    root = Path(root).resolve()
    data = root / "data"
    remote = (data / "server.yaml").exists()
    seen = ""
    if remote:
        cache = data / "server_cache.json"
        saved = json.loads(cache.read_text(encoding="utf-8")) if cache.exists() else {}
        suppressors, others = saved.get("suppressors", []), saved.get("sbrs", [])
        seen = saved.get("seen", "")
    else:
        suppressors, others = read_csv(data / "suppressors.csv"), read_csv(data / "sbrs.csv")
    folder = (root / "out" / "approved").resolve()
    index = {row.get("eform_id", ""): row.get("file", "")
             for row in read_csv(folder / "index.csv")}
    items = []
    for group, rows in (("inventory", suppressors), ("other", others)):
        for number, row in enumerate(rows):
            def get(key):
                return str(row.get(key) or "").strip()

            serial = get("serial_number")
            if not serial:
                continue
            pdf = ""
            for name in (index.get(get("eform_id")), f"{serial}.pdf"):
                if name:
                    candidate = (folder / name).resolve()
                    if candidate.is_relative_to(folder) and candidate.is_file():
                        pdf = str(candidate)
                        break
            items.append({
                "id": f"{group}:{number}:{serial}", "serial": serial,
                "kind": get("type") or ("Other NFA" if group == "other" else "Silencer"),
                "caliber": get("caliber"), "length": get("overall_length"),
                "status": "approved" if group == "other" else (get("status").lower() or "queued"),
                "filed": get("filed_date"), "approved": get("approved_date"),
                "application": get("application_number"), "eform": get("eform_id"),
                "conditions": get("conditions"), "design": get("design"), "model": get("model"),
                "built": get("built").lower() == "yes", "pdf": pdf,
                # Marked approved by hand (engine.py mark_approved): nothing from ATF's own form is recorded, so it can be undone
                "manual": (group == "inventory" and not remote and get("status").lower() == "approved"
                            and not get("control_number") and not pdf),
            })
    items.sort(key=lambda item: [int(part) if part.isdigit() else part.lower()
                                for part in re.split(r"(\d+)", item["serial"])])
    return {"items": items, "remote": remote, "seen": seen,
            "configured": (data / "trust.yaml").exists()}


if __name__ == "__main__":
    try:
        print(json.dumps(snapshot(sys.argv[1])))
    except Exception as error:
        print(f"Couldn't read inventory: {error}", file=sys.stderr)
        sys.exit(1)
