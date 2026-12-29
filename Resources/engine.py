"""The Mac app's native screens call the helper's engine through this script: one call per run.

  python engine.py <project folder> <method>     (JSON parameters on stdin)
  -> stdout: {"ok": true, "result": ...} or {"ok": false, "error": "..."}

Every write goes through the same atf.py functions the menu uses (add_queued, edit_queued, remove_queued,
record_builds, clear_build), so server mode, versions and the outbox behave exactly as in the terminal; the same
checks as the menu's flows run first. After a write, run_backups() runs as it does before each home screen.
Nothing here files, opens a browser or reads eForms: those stay in the guided workflows.
Keep it Python 3.9-compatible like the rest of the project.
"""
import csv
import hashlib
import json
import os
import re
import sys
from datetime import date
from pathlib import Path

atf = ui = None


def _rows():
    return atf.load_rows()


def _find(rows, serial):
    want = str(serial or "").strip().upper()
    for r in rows:
        if r["serial_number"].upper() == want:
            return r
    raise ValueError(f"{serial} isn't in the inventory")


def _inches_problem(v, what="Overall length"):
    ok = ui._inches(str(v or ""))
    return None if ok is True else f"{what}: {ok}"


def add_defaults(_):
    rows = _rows()
    suppressors = [r for r in rows if not atf.is_nfa_row(r)]
    last = suppressors[-1] if suppressors else {"serial_number": "", "caliber": "", "overall_length": ""}
    length = last.get("overall_length") or str((ui._settings().get("firearm") or {}).get("overall_length") or "12")
    return {"serial": ui.next_serial(last["serial_number"]), "caliber": last["caliber"], "length": length}


def _plan(p, rows):
    """The add_flow checks, as a list of problems + the serials it would add."""
    problems = []
    try:
        count = int(p.get("count") or 0)
    except (TypeError, ValueError):
        count = 0
    if not 1 <= count <= 100:
        problems.append("How many: a number from 1 to 100")
        count = 1
    first = str(p.get("serial") or "").strip()
    caliber = str(p.get("caliber") or "").strip()
    length = str(p.get("length") or "").strip()
    serials = []
    if not first:
        problems.append("Enter a serial number")
    else:
        serials = ui.serial_run(first, count)
        if not serials:
            problems.append("To add several, the serial needs a number to count up from")
    taken = {r["serial_number"].upper() for r in rows}
    clash = [s for s in serials if s.upper() in taken]
    if clash:
        problems.append("Already in your list: " + ", ".join(clash))
    if not caliber:
        problems.append("Enter a caliber")
    bad = _inches_problem(length)
    if bad:
        problems.append(bad)
    return serials, caliber, length, problems


def add_preview(p):
    serials, _, _, problems = _plan(p, _rows())
    return {"serials": serials, "problems": problems}


def add(p):
    rows = _rows()
    serials, caliber, length, problems = _plan(p, rows)
    if problems:
        raise ValueError("; ".join(problems))
    atf.add_queued([{"caliber": caliber, "serial_number": s, "overall_length": length, "status": ""} for s in serials])
    atf.run_backups()
    return {"added": serials}


SUPPRESSOR_FIELDS = ("serial_number", "caliber", "overall_length", "model")  # model: "" = the settings model
NFA_FIELDS = SUPPRESSOR_FIELDS + ("mfr_name", "mfr_address", "mfr_country", "model", "barrel_length", "description",
                                  "photo")
NFA_UPPER = ("mfr_name", "mfr_address", "mfr_country", "model", "description")


def edit(p):
    """Change a QUEUED row (filed/approved rows are the record of what was submitted: locked, as in the menu)."""
    rows = _rows()
    r = _find(rows, p.get("serial"))
    if r["status"] != "":
        raise ValueError(f"{r['serial_number']} is {r['status']}: only queued items can be changed")
    nfa = atf.is_nfa_row(r)
    allowed = NFA_FIELDS if nfa else SUPPRESSOR_FIELDS
    changes = {}
    for k, v in (p.get("changes") or {}).items():
        if k not in allowed:
            raise ValueError(f"{k} can't be changed here")
        v = str(v or "").strip()
        if k == "photo":
            v = ui._clean_path(v) if v else ""
        elif k in NFA_UPPER and (nfa or k == "model"):
            v = v.upper()
        if v != (r.get(k) or ""):
            changes[k] = v
    if not changes:
        return {"changed": []}
    others = {x["serial_number"].upper() for x in rows if x is not r}
    problems = []
    if "serial_number" in changes:
        if not changes["serial_number"]:
            problems.append("Enter a serial number")
        elif changes["serial_number"].upper() in others:
            problems.append("That serial is already in the list")
    if "caliber" in changes:
        ok = ui._one_caliber(changes["caliber"]) if nfa else (bool(changes["caliber"]) or "Enter a caliber")
        if ok is not True:
            problems.append(ok)
    for k, what in (("overall_length", "Overall length"), ("barrel_length", "Barrel length")):
        if k in changes:
            bad = _inches_problem(changes[k], what)
            if bad:
                problems.append(bad)
    for k in ("mfr_name", "mfr_address", "mfr_country", "model") if nfa else ():
        if k in changes and not changes[k]:
            problems.append(f"{k.replace('_', ' ')}: required")
    if "description" in changes and len(changes["description"]) > atf.DESCRIPTION_MAX:
        problems.append(f"Description: {atf.DESCRIPTION_MAX} characters max")
    if nfa and not problems:
        problems += atf.nfa_row_problems(dict(r, **changes))
    if problems:
        raise ValueError("; ".join(problems))
    atf.edit_queued(r["serial_number"], changes, r.get("version"))
    atf.run_backups()
    return {"changed": sorted(changes)}


def remove(p):
    rows = _rows()
    r = _find(rows, p.get("serial"))
    if r["status"] != "":
        raise ValueError(f"{r['serial_number']} is {r['status']}: only queued items can be removed")
    atf.remove_queued(r["serial_number"], r.get("version"))
    atf.run_backups()
    return {"removed": r["serial_number"]}


def set_built(p):
    r = _find(_rows(), p.get("serial"))
    atf.record_builds({r["serial_number"]: str(p.get("design") or "").strip()})  # approved only; refuses otherwise
    atf.run_backups()
    return {"built": r["serial_number"]}


def clear_built(p):
    r = _find(_rows(), p.get("serial"))
    atf.clear_build(r["serial_number"])
    atf.run_backups()
    return {"cleared": r["serial_number"]}


def check_setup(_):
    return [{"level": level, "label": label, "detail": detail or ""} for level, label, detail, _path in atf.check_setup()]


def overview(_):
    """Local settings only (no server call): what the dashboard's 'next steps' needs."""
    configured = (atf.DATA / "trust.yaml").exists()
    return {"version": atf.__version__, "configured": configured,
            "problems": atf.settings_problems() if configured else [],
            "server": bool(atf.server_settings())}


def _packet_key(path):
    digest = hashlib.sha256(path.relative_to(atf.OUT.resolve()).as_posix().encode() + b"\0")
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def _mail_marker(key):
    return atf.OUT.parent / "data" / "mailed-packets" / key


def packet_mailed(p):
    root = atf.OUT.resolve()
    path = (root / p["relative"]).resolve()
    if (not path.is_relative_to(root) or not path.name.startswith("CLEO packet ")
            or path.suffix.lower() != ".pdf" or not isinstance(p["mailed"], bool)):
        raise ValueError("Choose a CLEO packet.")
    key = _packet_key(path)
    if key != p["key"]:
        raise ValueError("The packet has changed. Refresh the list before marking it.")
    marker = _mail_marker(key)
    if p["mailed"]:
        marker.parent.mkdir(parents=True, exist_ok=True)
        marker.touch()
    else:
        marker.unlink(missing_ok=True)
    return {"mailed": p["mailed"]}


def _page_signature(page):
    # The CLEO copies can have identical blank form streams and different filled widgets or images.
    return (page.get_text(), tuple(image["digest"] for image in page.get_image_info(hashes=True)),
            tuple((widget.field_name, str(widget.field_value)) for widget in page.widgets()))


def _packet_serials(folder, packets):
    import pymupdf
    from collections import defaultdict

    pages = defaultdict(set)
    log = defaultdict(set)
    log_path = folder / "packets.csv"
    if log_path.is_file() and not log_path.is_symlink():
        with log_path.open(encoding="utf-8-sig", newline="") as stream:
            for row in csv.DictReader(stream):
                if row.get("packet") and row.get("serial"):
                    log[row["packet"]].add(row["serial"])

    for source in folder.glob("*.cleo.pdf"):
        match = re.fullmatch(r"(?:Form1|5320\.23)_([^.]+)(?:\..+)?\.cleo\.pdf", source.name)
        if not match or source.is_symlink():
            continue
        try:
            with pymupdf.open(source) as doc:
                pages[_page_signature(doc[0])].add(match[1])
        except (RuntimeError, ValueError, IndexError):
            continue

    for packet in packets:
        try:
            with pymupdf.open(packet["path"]) as doc:
                cover = re.search(r"notification that (\d+) applications? to", doc[0].get_text(), re.I)
                if not cover:
                    continue
                count = int(cover[1])
                matches = [pages[sig] for page in list(doc)[1:]
                           if (sig := _page_signature(page)) in pages]
                certain = {next(iter(values)) for values in matches if len(values) == 1}
                # Recipient packets share the batch log but may contain only a subset of its serials.
                batch = packet["name"].split(".", 1)[0] + ".pdf"
                logged = log[batch]
                if len(certain) != count and len(logged) == count and certain <= logged:
                    if matches and all(values & logged for values in matches) and all(
                            any(serial in values for values in matches) for serial in logged):
                        certain = logged
                if len(certain) == count:
                    packet["serials"] = sorted(certain)
        except (RuntimeError, ValueError, IndexError):
            continue


def documents(_):
    """Read-only catalog of generated workspace documents; never follows links outside out/."""
    folder = atf.OUT.resolve()
    files = []
    if folder.is_dir():
        for path in sorted(folder.rglob("*")):
            resolved = path.resolve()
            if not resolved.is_relative_to(folder) or not path.is_file():
                continue
            relative = path.relative_to(folder)
            name = str(relative).lower()
            suffix = path.suffix.lower()
            if suffix not in (".pdf", ".xlsx", ".xls", ".csv", ".json", ".zip", ".txt"):
                continue
            if relative.parts[0].lower() == "approved" and suffix == ".pdf":
                group = "Approved PDFs"
            elif "5320.23" in name:
                group = "5320.23 copies"
            elif suffix == ".pdf" and path.name.startswith("CLEO packet "):  # atf.make_cleo_packets' naming
                group = "CLEO packets"
            elif suffix in (".xlsx", ".xls", ".csv") and path.name.lower() != "index.csv":
                group = "Exports"
            else:
                group = "Other documents"
            files.append({"path": str(resolved), "name": path.name, "relative": str(relative),
                          "group": group, "modified": path.stat().st_mtime})
    packet_dirs = {}
    for file in files:
        if file["group"] == "CLEO packets":
            path = Path(file["path"])
            key = _packet_key(path)
            file.update(key=key, mailed=_mail_marker(key).is_file(), serials=[])
            packet_dirs.setdefault(path.parent, []).append(file)
    for directory, packets in packet_dirs.items():
        _packet_serials(directory, packets)
    return {"folder": str(folder), "files": files}


def export(_):
    return {"path": str(atf.export_inventory())}


def _presets():
    """No bundled fallback here (unlike _builder): a helper without presets also ignores a queued row's own model, so
    its Form 1s would be filed with the settings model instead of the preset's."""
    try:
        import presets as _p
    except ModuleNotFoundError as e:
        if e.name != "presets":
            raise
        raise ValueError("The eforms-form1 folder in use doesn't support presets. To use them, choose "
                         "Debug > Use built-in helper")
    return _p


def _preset_files(folder):
    """{id: file} for the presets in one folder (files that don't parse are left out)."""
    import yaml
    out = {}
    for f in sorted(folder.glob("*.yaml")) if folder.is_dir() else []:
        try:
            doc = yaml.safe_load(f.read_text(encoding="utf-8"))
        except (OSError, yaml.YAMLError):
            continue
        if isinstance(doc, dict) and str(doc.get("id") or "").strip():
            out[str(doc["id"]).strip()] = f
    return out


def _slug(text):
    return re.sub(r"[^a-z0-9]+", "-", str(text or "").lower()).strip("-")[:40].strip("-")


def presets(_):
    """The submission presets (shared presets/ + your data/presets/), for the preset picker. `shared` = a shared
    preset has this id (so deleting your copy brings the shared one back)."""
    found, problems = _presets().load_presets()
    shared = _preset_files(atf.ROOT / "presets")
    return {"presets": [{"id": k, "name": v["name"], "designer": str(v.get("designer") or ""),
                         "source": str(v.get("source") or ""), "origin": v["origin"], "shared": k in shared,
                         "variants": [{"id": x["id"], "label": x["label"], "model": x["model"],
                                       "overall_length": x["overall_length"],
                                       "calibers": [{"value": str(c["value"]), "label": str(c.get("label") or c["value"])}
                                                    for c in x["calibers"]]} for x in v["variants"]]}
                        for k, v in found.items()],
            "problems": problems}


def preset_save(p):
    """Save one of your presets to data/presets/ (the checks the loader makes first; nothing is written if one fails).
    p: {"preset": {name, designer, source, variants: [{id?, label, model, overall_length, calibers: [{value, label}]}]},
    "replaces": id being edited (it keeps that id; saving a shared preset makes your copy, which replaces it)}.
    -> {"saved": bool, "id": str, "problems": [str]}"""
    import yaml
    src = p.get("preset") or {}
    name = str(src.get("name") or "").strip()
    replaces = str(p.get("replaces") or "").strip()
    pid = replaces or _slug(name)
    problems = []
    if not name:
        problems.append("Name: give the preset a name")
    elif not pid or not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.-]{0,63}", pid):
        problems.append("Name: use letters or numbers")
    found, _ = _presets().load_presets()
    if not replaces and pid in found:
        problems.append(f"Name: there is already a preset called {found[pid]['name']}; edit that one or pick another name")
    variants, seen = [], set()
    for n, v in enumerate(src.get("variants") or [], 1):
        label = str(v.get("label") or "").strip()
        model = str(v.get("model") or "").strip().upper()
        length = str(v.get("overall_length") or "").strip()
        calibers = [{"value": str(c.get("value") or "").strip(),
                     "label": str(c.get("label") or "").strip() or str(c.get("value") or "").strip()}
                    for c in v.get("calibers") or [] if str(c.get("value") or "").strip()]
        if not (label or model or length or calibers):
            continue  # an empty row the person added and never filled in
        vid = str(v.get("id") or "").strip() or _slug(label or model) or f"model-{n}"
        base, k = vid, 2
        while vid in seen:
            vid, k = f"{base}-{k}", k + 1
        seen.add(vid)
        variants.append({"id": vid, **({"label": label} if label else {}), "model": model, "overall_length": length,
                         "calibers": calibers})
    doc = {"id": pid, "name": name}
    for key in ("designer", "source"):
        if str(src.get(key) or "").strip():
            doc[key] = str(src[key]).strip()
    doc["variants"] = variants
    problems += ["Add at least one model" if x == "Preset: no variants" else re.sub(r"^Preset variant (\d+)", r"Model \1", x)
                 for x in _presets().validate(doc, "Preset") if not x.startswith(("Preset: id", "Preset: name"))]
    if problems:
        return {"saved": False, "id": pid, "problems": problems}
    folder = atf.DATA / "presets"
    folder.mkdir(parents=True, exist_ok=True)
    target = _preset_files(folder).get(pid) or folder / f"{_slug(pid) or 'preset'}.yaml"
    text = ("# Made in NFA Desk. Shared presets are in presets/; this one is yours (data/presets/).\n"
            + yaml.safe_dump(doc, sort_keys=False, allow_unicode=True, default_flow_style=False))
    tmp = target.with_suffix(".yaml.tmp")
    tmp.write_text(text, encoding="utf-8")
    os.replace(tmp, target)
    return {"saved": True, "id": pid, "problems": []}


def preset_delete(p):
    """Delete one of your presets from data/presets/ (shared presets can't be deleted; a shared one with the same id
    comes back). -> {"deleted": id, "shared": bool}"""
    pid = str(p.get("id") or "").strip()
    f = _preset_files(atf.DATA / "presets").get(pid)
    if f is None:
        raise ValueError("Only your own presets can be deleted")
    f.unlink()
    return {"deleted": pid, "shared": pid in _preset_files(atf.ROOT / "presets")}


def _preset_plan(p, rows):
    found, _ = _presets().load_presets()
    preset = found.get(str(p.get("preset") or ""))
    if preset is None:
        return [], ["Pick a preset"]
    return _presets().plan(preset, p.get("picks") or [], p.get("serial"), p.get("model_mode") or "keep", rows,
                           ui.serial_run)


def preset_preview(p):
    """What a preset submission would queue: one line per serial, and the problems (nothing is saved)."""
    planned, problems = _preset_plan(p, _rows())
    return {"rows": [{k: r[k] for k in ("serial_number", "caliber", "overall_length", "model")} for r in planned],
            "problems": problems}


def preset_add(p):
    """Queue a preset submission (the same checks as preset_preview first). Filing is still its own step."""
    planned, problems = _preset_plan(p, _rows())
    if problems:
        raise ValueError("; ".join(problems))
    atf.add_queued([{k: v for k, v in r.items() if not k.startswith("_")} for r in planned])
    atf.run_backups()
    return {"added": [r["serial_number"] for r in planned]}


def resolve(p):
    """A pending row (Sign & Submit clicked, confirmation never read): filed with its application number, or queued."""
    r = _find(_rows(), p.get("serial"))
    if r["status"] != "pending":
        raise ValueError(f"{r['serial_number']} isn't pending")
    if p.get("filed"):
        num = str(p.get("number") or "").strip()
        if not num.isdigit():
            raise ValueError("Application number: digits only")
        atf.resolve_pending(r["serial_number"], num)
    else:
        atf.resolve_pending(r["serial_number"])
    atf.run_backups()
    return {"serial": r["serial_number"], "status": "filed" if p.get("filed") else ""}


def mark_approved(p):
    """The person has ATF's approval but Check approvals never matched it: record a filed or pending row as approved,
    through the same functions Check approvals uses. A later check that does find the form fills in the rest."""
    r = _find(_rows(), p.get("serial"))
    serial = r["serial_number"]
    if r["status"] not in ("filed", "pending"):
        raise ValueError(f"{serial} is {r['status'] or 'queued'}: only filed or pending items can be marked approved")
    text = str(p.get("date") or "").strip()
    if text:
        approved, filed = atf._date(text), atf._date(r["filed_date"])
        if approved is None:
            raise ValueError("Approval date: use MM/DD/YYYY, or leave it empty")
        if approved > date.today():
            raise ValueError("Approval date: that's in the future")
        if filed and approved < filed:
            raise ValueError(f"Approval date: that's before it was filed ({r['filed_date']})")
        text = approved.strftime("%m/%d/%Y")
    nfa = atf.is_nfa_row(r)
    if nfa and atf.server_settings():
        raise ValueError(f"{serial}: with an inventory server, only suppressors can be marked approved by hand")
    record = {"serial": serial, "type": r["type"] if nfa else "SILENCER", "approved": True, "approval_date": text,
              "caliber": r["caliber"], "model": r["model"], "barrel_length": r["barrel_length"],
              "overall_length": r["overall_length"], "eform_id": r["eform_id"]}
    if nfa:
        atf.record_sbrs([record])  # leaves the queue for data/sbrs.csv, as it does when its approval is found
    else:
        atf.apply_approvals([record])
    atf.run_backups()
    return {"serial": serial, "status": "approved"}


def unmark_approved(p):
    """Undo mark_approved (wrong item): back to filed. Refused once ATF's own approval is recorded, or it's built."""
    if atf.server_settings():
        raise ValueError("An approval recorded on an inventory server can't be undone here")
    rows = _rows()
    r = _find(rows, p.get("serial"))
    serial = r["serial_number"]
    if r["status"] != "approved":
        raise ValueError(f"{serial} isn't approved")
    if r["control_number"] or atf.approved_pdf_for(r):
        raise ValueError(f"{serial}: its approval came from eForms, so it can't be undone")
    if atf.is_built(r):
        raise ValueError(f"{serial} is marked built: clear that first")
    r.update(status="filed", approved_date="")
    atf.save_rows(rows)
    atf.run_backups()
    return {"serial": serial, "status": "filed"}


def file_plan(p):
    """Read-only: whether these queued serials can be filed now, and the confirmation the filing sheet shows.
    Nothing is stamped or opened (the filing job does that once the person confirms)."""
    rows = _rows()
    serials = [str(s).strip().upper() for s in p.get("serials") or []]
    probs = list(atf.settings_problems())
    picked = [r for r in rows if r["serial_number"].upper() in serials]
    missing = sorted(set(serials) - {r["serial_number"].upper() for r in picked})
    if missing:
        probs.append("Not in the inventory: " + ", ".join(missing))
    force = bool(p.get("force"))
    for r in picked:
        if r["status"] in atf.SKIP and not force:
            probs.append(f"{r['serial_number']} is {r['status'] or 'skipped'}: re-file it from Advanced")
    probs += [x for r in picked for x in atf.nfa_row_problems(r)]
    if not probs and atf.server_settings() and any(atf.needs_queue_cols([r]) for r in picked):
        why = atf.nfa_server_problem()
        if why:
            probs.append(why)
    settings = ui._settings() if (atf.DATA / "trust.yaml").exists() else {}
    others = atf.other_rps(settings) if settings else []
    individual = bool(settings) and atf.applicant_type(settings) == "individual"
    fa = (settings.get("firearm") or {}) if settings else {}
    deflen, defmodel = str(fa.get("overall_length") or "12"), str(fa.get("model") or "N/A")
    items = []
    for r in sorted(picked, key=lambda r: serials.index(r["serial_number"].upper())):
        nfa = atf.is_nfa_row(r)
        items.append({"serial": r["serial_number"], "caliber": r["caliber"],
                      "overall_length": r["overall_length"] or deflen, "model": r.get("model") or defmodel,
                      "type": atf.nfa_short(r["type"].upper()) if nfa else "Suppressor",
                      "barrel_length": r.get("barrel_length", "") if nfa else "", "photo": bool(r.get("photo"))})
    return {"items": items, "problems": probs, "individual": individual,
            "others": [str(x.get("title") or "") for x in others],
            "ssn_question": "your SSN" if not others else "the SSNs (yours and each other responsible person's)",
            "cleo_line": ui._cleo_line(individual, 1 if settings and not individual else 0).strip() if settings else "",
            "answers_line": ui._answers_line(settings).strip() if individual else ""}


# ---------- Settings (the menu's Settings wizard, as one native form) ----------

def settings_get(_):
    """data/trust.yaml as saved (personal, local only) plus the lists the form needs. Read-only."""
    path = atf.DATA / "trust.yaml"
    import yaml
    t = yaml.safe_load(path.read_text(encoding="utf-8-sig")) if path.exists() else {}
    return {"exists": path.exists(), "settings": t or {}, "template": (atf.FORMS / "5320.23.pdf").is_file(),
            "applicant_type": atf.applicant_type(t or {}),
            "options": {"states": ui.STATES, "races": atf.RACES, "suffixes": atf.NAME_SUFFIXES, "sexes": ["Male", "Female"],
                        "questions": [{"id": q, "text": x} for q, x in atf.QUESTIONS_11],
                        "default_description": ui.DEFAULT_DESCRIPTION, "description_max": atf.DESCRIPTION_MAX,
                        "generator_url": ui.GENERATOR_URL, "disclaimer": ui.DISCLAIMER}}


def settings_read_template(p):
    """Answers read from a 5320.23 made with the generator (never the SSN): yours = dotted settings paths
    ("trust.name", "cleo.official"...), another responsible person's (person: true) = their keys. {} if unreadable."""
    path = Path(ui._clean_path(str(p.get("path") or "")))
    if not path.is_file() or path.suffix.lower() != ".pdf":
        raise ValueError("Pick the 5320.23 PDF")
    try:
        return {"values": (atf.read_person if p.get("person") else atf.read_template)(path) or {}}
    except Exception:
        return {"values": {}}


def _check(errors, where, value, test):
    ok = test(str(value if value is not None else ""))
    if ok is not True:
        errors.append(f"{where}: {ok}")


def _state_ok(s):
    return s.strip().upper() in {x.upper() for x in ui.STATES} or "Pick a state from the list"


def _person_errors(errors, who, person, other):
    _check(errors, f"{who} title", person.get("title"), ui._need)
    if other:
        for k in ("first_name", "last_name"):
            _check(errors, f"{who} {k.replace('_', ' ')}", person.get(k), ui._need)
        if person.get("suffix") and person["suffix"] not in atf.NAME_SUFFIXES:
            errors.append(f"{who} suffix: pick one from the list")
    _check(errors, f"{who} date of birth", person.get("dob"), ui._date)
    if str(person.get("sex") or "").title() not in ("Male", "Female"):
        errors.append(f"{who} sex: Male or Female")
    have = atf.races(person)
    if not have or any(r not in atf.RACES for r in have):
        errors.append(f"{who} race/ethnicity: tick at least one from the list")
    if atf.born_in_us(person):
        _check(errors, f"{who} state of birth", (person.get("place_of_birth") or {}).get("state"), _state_ok)
    elif not str((person.get("place_of_birth") or {}).get("country") or "").strip():
        errors.append(f"{who} country of birth: required")
    addr = person.get("home_address") or {}
    _check(errors, f"{who} state of residence", addr.get("state"), _state_ok)
    if other:
        for k in ("street", "zip", "city"):
            _check(errors, f"{who} home {k}", addr.get(k), ui._need)
        _check(errors, f"{who} fingerprint file", person.get("eft"), ui._file(suffixes=(".eft",)))
        _check(errors, f"{who} photo", person.get("photo"), ui._file(suffixes=(".jpg", ".jpeg", ".png")))


def settings_errors(t, new_template=None):
    """What stops these settings from being saved (the wizard's per-question checks); [] = can save."""
    errors, kind = [], atf.applicant_type(t)
    trust_filing = kind == "trust"
    if trust_filing:
        _check(errors, "Trust name", (t.get("trust") or {}).get("name"), ui._need)
        if not new_template and not (atf.FORMS / "5320.23.pdf").is_file():
            errors.append("5320.23 template: pick your signed 5320.23 PDF")
    if new_template:
        _check(errors, "5320.23 template", new_template, ui._file(suffixes=(".pdf",)))
    rps = t.get("responsible_persons") or [{}]
    _person_errors(errors, "You:", rps[0], False)
    cl = t.get("cleo") or {}
    for k, what in (("department", "agency"), ("official", "official's name"), ("title", "official's title")):
        _check(errors, f"CLEO {what}", cl.get(k), ui._need)
    ca = cl.get("address") or {}
    for k in ("street", "zip", "city", "county"):
        _check(errors, f"CLEO {k}", ca.get(k), ui._need)
    _check(errors, "CLEO state", ca.get("state"), _state_ok)
    fa = t.get("firearm") or {}
    _check(errors, "Model", fa.get("model"), ui._need)
    _check(errors, "Default overall length", fa.get("overall_length"), ui._inches)
    d = str(fa.get("description") or "").strip()
    if not d or len(d) > atf.DESCRIPTION_MAX:
        errors.append(f"Description: 1 to {atf.DESCRIPTION_MAX} characters")
    f = t.get("files") or {}
    _check(errors, "Fingerprint file", f.get("eft"), ui._file(suffixes=(".eft",)))
    _check(errors, "Photo", f.get("photo"), ui._file(suffixes=(".jpg", ".jpeg", ".png")))
    if trust_filing:
        _check(errors, "Trust document", f.get("trust_document"), ui._file(suffixes=(".pdf",)))
    for n, doc in enumerate(t.get("docs") or [], 1):
        _check(errors, f"Supporting document {n}", doc.get("path"), getattr(ui, "_upload_file", None) or ui._file())
        _check(errors, f"Supporting document {n} description", doc.get("description"), ui._need)
    if str(t.get("backup_folder") or "").strip():
        _check(errors, "Backup folder", t["backup_folder"], ui._backup_folder_ok)
    if trust_filing:
        for n, person in enumerate(rps[1:], 2):
            _person_errors(errors, f"Responsible person {n}:", person, True)
    else:
        ans = (t.get("individual") or {}).get("answers") or {}
        blank = [q for q, _ in atf.QUESTIONS_11 if ans.get(q) not in ("No", "Yes")]
        if blank:
            errors.append("Answer questions " + ", ".join(blank))
    return errors


def settings_validate(p):
    """Read-only draft validation: the save checks plus check_setup's file checks. No settings or files are written."""
    t = p.get("settings") or {}
    new_tpl = ui._clean_path(str(p.get("new_template") or "")) or None
    errors = settings_errors(t, new_tpl)
    docs = []

    def document(key, label, value, kind, suffixes):
        value = ui._clean_path(str(value or ""))
        error = ui._file(suffixes=suffixes)(value)
        check = atf._check_file(label, value, kind) if value else None
        level = "missing" if not value else "fail" if error is not True else check[0]
        detail = "Choose a file" if not value else str(error) if error is not True else check[2]
        if level == "ok" and key.startswith("template."):
            # An absolute template path lets the helper test-stamp the selected PDF in its own temporary
            # directory, without copying into forms/ or changing global helper paths/settings.
            try:
                problems = atf.template_problems({"template": str(Path(value).resolve())})
                if key == "template.0" and not problems:
                    import pymupdf
                    with pymupdf.open(value) as pdf:
                        atf._find_value_box(pdf[0], "cleo")
                level, detail = ("fail", "; ".join(problems)) if problems else ("ok", "stamps correctly (test serial and date)")
            except (Exception, SystemExit) as exc:
                level, detail = "fail", str(getattr(exc, "code", None) or exc)
            if level == "fail":
                errors.append(f"{label}: {detail}")
        docs.append({"key": key, "level": level, "detail": detail})
        if value and error is not True and not any(label.lower() in e.lower() for e in errors):
            errors.append(f"{label}: {error}")

    files = t.get("files") or {}
    document("files.eft", "Fingerprint file", files.get("eft"), "eft", (".eft",))
    document("files.photo", "Photo", files.get("photo"), "photo", (".jpg", ".jpeg", ".png"))
    if atf.applicant_type(t) == "trust":
        document("files.trust_document", "Trust document", files.get("trust_document"), "pdf", (".pdf",))
        current_tpl = atf.FORMS / "5320.23.pdf"
        document("template.0", "5320.23 template", new_tpl or (str(current_tpl) if current_tpl.is_file() else ""), "pdf", (".pdf",))
        for i, person in enumerate((t.get("responsible_persons") or [])[1:], 1):
            src = (p.get("copies") or {}).get(str(i + 1))
            name = person.get("template")
            template = src or (str(atf.FORMS / name) if name else "")
            document(f"template.{i}", f"Responsible person {i + 1}'s 5320.23", template, "pdf", (".pdf",))
            if not template:
                errors.append(f"Responsible person {i + 1}'s 5320.23: pick their signed 5320.23 PDF")
            for key, kind, suffixes in (("eft", "eft", (".eft",)), ("photo", "photo", (".jpg", ".jpeg", ".png"))):
                document(f"responsible_persons.{i}.{key}", f"Responsible person {i + 1}: {key}",
                         person.get(key), kind, suffixes)
    return {"errors": errors, "documents": docs}


def settings_save(p):
    """Save the Settings form: the same checks as the wizard first (nothing is saved if one fails). A new 5320.23
    template (yours: new_template; another responsible person's: copies {index: path}) is copied into forms/ only now.
    Returns what still blocks filing (settings_problems + the test-stamp of every template)."""
    import copy
    t = copy.deepcopy(p.get("settings") or {})
    new_tpl = ui._clean_path(str(p.get("new_template") or "")) or None
    path = atf.DATA / "trust.yaml"
    first = not path.exists()
    if first and not p.get("accept_disclaimer"):
        raise ValueError("Accept the disclaimer first")
    kind = atf.applicant_type(t)
    rps = [dict(x) for x in (t.get("responsible_persons") or [{}])]
    for person in rps:
        person["sex"] = str(person.get("sex") or "").title()
        pob = dict(person.get("place_of_birth") or {})
        if atf.born_in_us(person):
            pob["country"] = "United States of America"
        else:
            pob.update(country=str(pob.get("country") or "").strip().upper(), state="")
        person["place_of_birth"] = pob
        for k in ("eft", "photo"):
            if person.get(k):
                person[k] = ui._clean_path(str(person[k]))
    t["responsible_persons"] = rps if kind == "trust" else rps[:1]
    for k in ("eft", "photo", "trust_document"):
        if (t.get("files") or {}).get(k):
            t["files"][k] = ui._clean_path(str(t["files"][k]))
    t["docs"] = [{"path": ui._clean_path(str(d.get("path") or "")), "description": str(d.get("description") or "").strip().upper()}
                 for d in t.get("docs") or []]
    fa = dict(t.get("firearm") or {})
    fa.pop("manufacturer_code", None)  # no longer a setting (always FMI for a Form 1)
    fa["description"] = str(fa.get("description") or "").strip()
    t["firearm"] = fa
    if kind == "individual":
        ind = dict(t.get("individual") or {})
        ind["upin"] = atf.upin({"individual": ind})  # "N/A" etc. = none
        t["individual"] = ind
        if not (t.get("trust") or {}).get("name"):
            t.pop("trust", None)
    copies = {}
    others = t["responsible_persons"][1:]
    for i, person in enumerate(others):  # forms/5320.23_<name>.pdf, unique among the trust's responsible persons
        if not person.get("template"):
            taken, tag = {o.get("template") for o in others}, ui._slug(f"{person.get('first_name', '')} {person.get('last_name', '')}")
            n, name = 1, f"5320.23_{tag}.pdf"
            while name in taken:
                n += 1
                name = f"5320.23_{tag}-{n}.pdf"
            person["template"] = name
        src = (p.get("copies") or {}).get(str(i + 2))
        if src:
            src = Path(ui._clean_path(str(src)))
            if not src.is_file() or src.suffix.lower() != ".pdf":
                raise ValueError(f"Responsible person {i + 2}'s 5320.23: pick the PDF")
            copies[person["template"]] = src
        elif kind == "trust" and not (atf.FORMS / person["template"]).is_file():
            raise ValueError(f"Responsible person {i + 2}'s 5320.23: pick their signed 5320.23 PDF")
    errors = settings_errors(t, new_tpl)
    if errors:
        raise ValueError("; ".join(errors))
    if str(t.get("backup_folder") or "").strip():
        t["backup_folder"] = ui._clean_path(str(t["backup_folder"]))
    else:
        t.pop("backup_folder", None)
    old_folder = atf.backup_folder() if path.exists() else None
    if first:
        t["accepted_disclaimer"] = __import__("datetime").date.today().isoformat()
    if new_tpl:  # only now, so a refused save never replaces the old template
        atf.FORMS.mkdir(exist_ok=True)
        (atf.FORMS / "5320.23.pdf").write_bytes(Path(new_tpl).read_bytes())
    ui._save_settings(t, copies)
    if t.get("backup_folder") and t["backup_folder"] != old_folder:
        atf.note_backup_folder_set()  # as Settings > Backups does: the stale-folder warning counts from now
    if not atf.SUPP.exists():
        atf.save_rows([])
    others = atf.other_rps(t)
    problems = atf.settings_problems(t) + (ui._check_template(others) if kind == "trust" else [])
    return {"problems": problems}


# ---------- Other NFA items and Advanced ----------

def _nfa_row(p, rows):
    """The menu's add_nfa_flow checks for one SBR / SBS / AOW: (row, {field: problem})."""
    kind = str(p.get("type") or "").strip().upper()
    errors = {}
    if kind not in ui.NFA_KINDS:
        errors["type"] = "Pick a type"
    unit = "GAUGE" if kind == "SHORT BARRELED SHOTGUN" else "CALIBER"
    row = {"type": kind, "unit": unit, "status": ""}
    for key in ("serial_number", "mfr_name", "mfr_address", "mfr_country", "model", "caliber", "barrel_length",
                "overall_length", "description"):
        v = str(p.get(key) if p.get(key) is not None else ("UNITED STATES" if key == "mfr_country" else "")).strip()
        row[key] = v if key in ("serial_number", "caliber", "barrel_length", "overall_length") else v.upper()
    taken = {r["serial_number"].upper() for r in rows}
    if not row["serial_number"]:
        errors["serial_number"] = "Required"
    elif row["serial_number"].upper() in taken:
        errors["serial_number"] = "That serial is already in the list"
    for key in ("mfr_name", "mfr_address", "mfr_country", "model"):
        if not row[key]:
            errors[key] = "Required"
    ok = ui._one_caliber(row["caliber"])
    if ok is not True:
        errors["caliber"] = ok
    for key in ("barrel_length", "overall_length"):
        ok = ui._inches(row[key])
        if ok is not True:
            errors[key] = ok
    if len(row["description"]) > atf.DESCRIPTION_MAX:
        errors["description"] = f"{atf.DESCRIPTION_MAX} characters max"
    row["photo"] = ui._clean_path(str(p.get("photo") or "")) if str(p.get("photo") or "").strip() else ""
    if not errors:
        for prob in atf.nfa_row_problems(row):
            errors.setdefault("photo" if "photo" in prob else "other", prob.split(": ", 1)[-1])
    return row, errors


def nfa_preview(p):
    """Checks for an SBR / SBS / AOW form; nothing is saved. {"errors": {field: problem}, "server_problem": str}."""
    _, errors = _nfa_row(p, _rows())
    return {"errors": errors, "server_problem": atf.nfa_server_problem() or ""}


def nfa_add(p):
    why = atf.nfa_server_problem()
    if why:
        raise ValueError(f"Can't add an SBR or other NFA item: {why}")
    row, errors = _nfa_row(p, _rows())
    if errors:
        raise ValueError("; ".join(f"{k.replace('_', ' ')}: {v}" for k, v in errors.items()))
    atf.add_queued([row])
    atf.run_backups()
    return {"added": row["serial_number"]}


def refile_candidates(_):
    """Advanced > Re-file: disapproved rows first, then filed ones (newest first). File them with file_plan/filing.py
    and force: the person confirms in the app that a SECOND application is meant."""
    rows = _rows()
    out = [{"serial": r["serial_number"], "caliber": r["caliber"], "status": r["status"],
            "application": ui.short(r["application_number"]) if r["application_number"] else ""}
           for r in rows if r["status"] == "disapproved"]
    out += [{"serial": r["serial_number"], "caliber": r["caliber"], "status": r["status"],
             "application": ui.short(r["application_number"]) if r["application_number"] else ""}
            for r in rows[::-1] if r["status"] == "filed"]
    return {"items": out}


def redate(p):
    """Advanced > Regenerate a 5320.23 with a different signature date (every responsible person's, and the CLEO copies)."""
    r = _find(_rows(), p.get("serial"))
    when = str(p.get("date") or "").strip()
    ok = ui._date(when)
    if ok is not True:
        raise ValueError(f"Signature date: {ok}")
    written, problems = [], []
    for dest, missing in atf.stamp_all(r, when):
        (problems.append(f"{Path(dest).name}: not found after stamping: {', '.join(missing)}") if missing
         else written.append(Path(dest).name))
    for _n, dest, probs in atf.stamp_cleo_all(r, when):
        if probs:
            problems.append("CLEO copy: " + "; ".join(probs))
        elif dest:
            written.append(Path(dest).name)
    return {"written": written, "problems": problems}


def preview(p):
    """Advanced > Preview the steps for a row: the dry run's lines (no browser). Stamps today's 5320.23s first if a
    trust has none for this serial, as the menu does."""
    from datetime import date as _date
    from types import SimpleNamespace
    rows = _rows()
    r = _find(rows, p.get("serial"))
    i = rows.index(r)
    settings = ui._settings()
    if atf.applicant_type(settings) == "trust" and not any(atf.OUT.glob(f"5320.23*_{r['serial_number']}.pdf")):
        atf.stamp_all(r, _date.today().strftime("%m/%d/%Y"))
    lines = []
    atf.emit = lambda kind, text, **d: lines.append({"kind": kind, "text": str(text).strip("\n")})
    atf.file_rows(rows, [i], SimpleNamespace(dry=True, submit=False, auto_affirm=True, skip_ssn=False, capture=False))
    return {"lines": lines}


def backup_now(_):
    """Back up now (Settings > Backups): the records ZIP, and the backup folder if one is set."""
    res = atf.run_backups(force=True)
    files, size = res.get("copied") or (0, 0)
    return {"records": Path(res["records"]).name if res.get("records") else "", "folder": res.get("folder") or "",
            "copied_files": files, "copied_bytes": size, "error": res.get("error") or ""}


# ---------- CLEO copies of the 5320.23 templates (Settings > CLEO copies; saved right away, as in the menu) ----------

def _people():
    return [None] + atf.other_rps(ui._settings())


def cleo_copies(_):
    """Each responsible person's CLEO-copy template: set or not (you are person 1). Titles only, never names."""
    return {"people": [{"person": n, "who": "Your 5320.23" if p is None else f"Responsible person {n} ({p.get('title', '')})",
                        "set": atf.cleo_template(p).is_file()} for n, p in enumerate(_people(), 1)]}


def cleo_copy_set(p):
    """Copy in the CLEO copy of a signed 5320.23 (the generator's, footer "CLEO Copy") and test-stamp it; a copy that
    doesn't stamp is refused and the old one kept. Returns {"warning": str} (answers that differ from the ATF copy)."""
    people = _people()
    n = int(p.get("person") or 0)
    if not 1 <= n <= len(people):
        raise ValueError("Pick a responsible person")
    person, dest = people[n - 1], atf.cleo_template(people[n - 1])
    src = Path(ui._clean_path(str(p.get("path") or "")))
    if not src.is_file() or src.suffix.lower() != ".pdf":
        raise ValueError("Pick the CLEO copy PDF")
    try:
        kind = atf.copy_kind(src)
    except Exception:
        kind = None
    if kind != "CLEO":
        raise ValueError("That's the ATF copy: choose the CLEO copy (its footer says \"CLEO Copy\")" if kind == "ATF"
                         else "That doesn't look like a 5320.23 CLEO copy from the generator")
    old = dest.read_bytes() if dest.is_file() else None
    atf.FORMS.mkdir(exist_ok=True)
    dest.write_bytes(src.read_bytes())
    probs = atf.template_problems(person, cleo=True)
    if probs:  # keep what worked before
        dest.write_bytes(old) if old is not None else dest.unlink()
        raise ValueError("It doesn't stamp: " + "; ".join(probs) + ". Not saved")
    return {"warning": ui._cleo_differs(person, dest) or ""}


def cleo_copy_remove(p):
    people = _people()
    n = int(p.get("person") or 0)
    if not 1 <= n <= len(people):
        raise ValueError("Pick a responsible person")
    atf.cleo_template(people[n - 1]).unlink(missing_ok=True)
    return {"removed": n}


# ---------- Make a 5320.23 template in the app (the helper's build_5320; replaces the external generator) ----------
# The SSN is optional and only ever travels in the template_build call: it is printed on the ATF copy and nowhere else
# (not in settings, not in any answer this script returns, not read back).

def _builder():
    """The folder's own builder, else the one in the helper bundled with the app (the original eforms-form1 has none).
    The bundled src goes last on the path, so atf stays the folder's: Settings and out/ are still its own."""
    try:
        import build_5320 as _b
    except ModuleNotFoundError as e:
        if e.name != "build_5320":
            raise
        here = Path(__file__).resolve().parent  # Mac: Resources/helper; Windows and Linux: helper next to Resources
        src = next((d / "helper" / "src" for d in (here, here.parent)
                    if (d / "helper" / "src" / "build_5320.py").is_file()), None)
        if src is None:
            raise ValueError("The eforms-form1 folder in use has no 5320.23 builder. Choose Debug > Use built-in helper")
        sys.dont_write_bytecode = True  # a __pycache__ inside the app would break its signature
        sys.path.append(str(src))
        import build_5320 as _b
    return _b


def template_form(p):
    """The builder's questions (groups of fields) and the answers Settings already know for person n (1 = you)."""
    b = _builder()
    return {"groups": b.fields(), "values": b.defaults(int(p.get("person") or 1))}


def template_check(p):
    """Plain-language problems with the answers ([] = ready to sign and build). Nothing is written."""
    return {"problems": _builder().problems(p.get("answers") or {})}


def template_build(p):
    """Build the signed ATF copy and CLEO copy into out/templates/<time>/ from the answers and the signature PNG the app
    drew (its path). Returns their paths and PNG previews of both ATF-copy pages; the app then uses the paths exactly as
    if the person had chosen those PDFs (template, then CLEO copy). Settings and forms/ are not touched here."""
    import datetime as dt
    b = _builder()
    sig = Path(str(p.get("signature") or ""))
    if not sig.is_file():
        raise ValueError("Sign in the signature box first")
    folder = atf.OUT / "templates" / dt.datetime.now().strftime("%Y%m%d-%H%M%S")
    atf_copy, cleo_copy = b.build(p.get("answers") or {}, sig, folder)
    return {"atf": str(atf_copy), "cleo": str(cleo_copy), "previews": [str(x) for x in b.preview(atf_copy, folder)]}


# ---------- Updates (the menu's "Update to version …" / Advanced > Check for a new version now) ----------

def update_info(p):
    """What's new: {current, latest, newer, notes, blockers, kind}. force = ask GitHub now (else the last answer,
    which the menu refreshes at most every 20 h). latest "" = GitHub couldn't tell (offline?)."""
    import update
    rel = update.check(force=True) if p.get("force") else (update.available() or update._read_cache().get("latest"))
    rel = rel or {}
    newer = bool(rel.get("version")) and update.newer(rel["version"])
    return {"current": atf.__version__, "latest": rel.get("version") or "", "newer": newer,
            "notes": "\n".join(str(rel.get("notes") or "").strip().splitlines()[:60]),
            "blockers": update.blockers() if newer else [], "kind": update.kind()}


def update_apply(_):
    """Update this folder to the release last checked (the person confirmed in the app). Data, forms and out are never
    touched; replaced files go to .update-backup (ZIP installs). The next engine call runs the new code."""
    import update
    rel = update.available()
    if not rel:
        raise ValueError("No newer version to install (check again)")
    problems = update.blockers()
    if problems:
        raise ValueError("Not now: " + "; ".join(problems))
    try:
        res = update.apply(rel)
    except update.UpdateError as e:
        raise ValueError(f"Not updated: {e}")
    return {"version": res["version"], "packages": bool(res["packages"]), "server_api": bool(res["server_api"])}


METHODS = {f.__name__: f for f in (template_form, template_check, template_build, update_info, update_apply, cleo_copies, cleo_copy_set, cleo_copy_remove, add_defaults, add_preview, add, edit, remove, set_built, clear_built, check_setup,
                                   overview, documents, packet_mailed, export, presets, preset_save, preset_delete, preset_preview, preset_add, resolve, mark_approved, unmark_approved, file_plan,
                                   settings_get, settings_read_template, settings_validate, settings_save, nfa_preview, nfa_add,
                                   refile_candidates, redate, preview, backup_now)}


def main(argv):
    global atf, ui
    root, method = Path(argv[1]).resolve(), argv[2]
    out = sys.stdout
    sys.stdout = sys.stderr  # anything the engine prints must not corrupt the answer
    try:
        if method not in METHODS:
            raise ValueError(f"unknown method {method}")
        raw = sys.stdin.read() if not sys.stdin.isatty() else ""
        params = json.loads(raw) if raw.strip() else {}
        os.chdir(root)
        sys.path.insert(0, str(root / "src"))
        import atf as _atf  # noqa: E402
        import ui as _ui  # noqa: E402
        atf, ui = _atf, _ui
        answer = {"ok": True, "result": METHODS[method](params)}
    except SystemExit as e:
        answer = {"ok": False, "error": str(e.code) if isinstance(e.code, str) else "Stopped"}
    except Exception as e:  # ValueError, ServerReadOnly, remote.ServerError...: one readable line for the app
        msg = str(e).strip().splitlines()[0] if str(e).strip() else type(e).__name__
        answer = {"ok": False, "error": re.sub(r"\s+", " ", msg)}
    out.write(json.dumps(answer, ensure_ascii=False) + "\n")
    out.flush()


if __name__ == "__main__":
    main(sys.argv)
