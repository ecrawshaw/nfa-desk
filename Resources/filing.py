"""The Mac app's filing screen runs one batch through this script: the menu's File, with structured events instead
of a terminal. The person has already seen and confirmed the batch in the app (engine.py file_plan); that confirmation
is the menu's "Confirm and open the browser?" (= "I affirm" + authorization to Sign & Submit after every read-back
check passes). They still log in, enter the emailed code and the PIN in the browser.

  python filing.py <project folder>
  app -> stdin, first line: {"serials": [...], "ssn": bool, "force": bool, "confirmed": true}
                            other browser jobs (same events; "job" defaults to "file"):
                            {"job": "practice", "serial": str, "confirmed": true}   fill one, never submit
                            {"job": "approvals", "confirmed": true}                 Check approvals (read-only)
                            {"job": "cleo_packets", "serials": [...], "fetch": bool} CLEO packets (fetch: the
                                                                     missing Form 1 CLEO copies from eForms, read-only)
  then answers:             {"id": int, "value": str}   (to a "question")
  stdout, one JSON object per line:
    {"t": "phase", "name": "check" | "stamp" | "browser" | "result"}
    {"t": "stamped", "serial": str, "people": int}            5320.23s made and checked (dated today)
    {"t": "event", "kind": step|info|ok|warn|error|banner|section|row|expect|done, "text": str, ...}   atf.emit
    {"t": "question", "id": int, "kind": "continue" | "yesno" | "text", "text": str}   atf.ask
    {"t": "answered", "id": int}                            browser resolved the matching question automatically
    {"t": "result", "items": [{"serial", "status", "application_number", "submitted"}], "packets": [...], "cleo_later": int}
    {"t": "approvals", ...}  the Check approvals report (see approvals()); questions ask before recording anything
    {"t": "error", "message": str}                            nothing (more) was done; the batch stopped
Interrupt (SIGINT) = Ctrl-C: file_rows still logs out and closes the browser. Python 3.9-compatible.
"""
import itertools
import json
import os
import queue
import re
import sys
import threading
from datetime import date
from pathlib import Path
from types import SimpleNamespace

OUT = sys.stdout
_lock = threading.Lock()
_ids = itertools.count(1)
_input = queue.Queue()
_EOF = object()
_reader = None
LOGIN_POLL_INTERVAL = 1.0


def send(**msg):
    with _lock:
        OUT.write(json.dumps(msg, ensure_ascii=False, default=str) + "\n")
        OUT.flush()


def _read_stdin(stream, messages):
    if os.environ.get("NFADESK_STOP_FILE"):
        from stopwatch import stdin_lines
        stream = stdin_lines(stream)
    try:
        for line in stream:
            messages.put(line)
    finally:
        messages.put(_EOF)


def _read(timeout=None):
    global _reader
    if _reader is None:
        _reader = threading.Thread(target=_read_stdin, args=(sys.stdin, _input), daemon=True)
        _reader.start()
    if os.environ.get("NFADESK_STOP_FILE"):
        from stopwatch import read_queue
        line = read_queue(_input, timeout)
    else:
        line = _input.get(timeout=timeout)
    if line is _EOF:
        _input.put(_EOF)
        raise KeyboardInterrupt  # the app went away: stop as Ctrl-C would (file_rows logs out)
    return json.loads(line)


def question_kind(prompt):
    p = prompt.strip().lower()
    if re.search(r"\[y/n\]", p):
        return "yesno"
    if "press enter" in p and "type" not in p:
        return "continue"
    return "text"


def emit(kind, text, **data):
    send(t="event", kind=kind, text=str(text).strip("\n"), **data)


def ask(prompt):
    qid = next(_ids)
    kind = question_kind(prompt)
    text = str(prompt).strip()
    if kind == "continue":
        text = re.sub(r"press Enter", "click Continue", text, flags=re.IGNORECASE)
    send(t="question", id=qid, kind=kind, text=text)
    while True:
        msg = _read()
        if msg.get("id") == qid:
            return str(msg.get("value") or "")


def wait_for_login(page, prompt, _original=None):
    """Watch the browser and app answers on this thread; only stdin reading runs in the daemon.
    Only for "wait for the eForms home page" prompts: others (open a Form 1 yourself first) keep atf's own wait."""
    if "eforms home page" not in str(prompt).lower() and _original is not None:
        return _original(page, prompt)
    def question():
        qid = next(_ids)
        send(t="question", id=qid, kind="continue",
             text="Log in to eForms in the browser window, MFA included. "
                  "NFA Desk carries on by itself once your eForms home page shows.")
        return qid

    qid = question()
    while True:
        for tab in [page] + [t for t in page.context.pages if t is not page]:
            try:
                logged_in = tab.get_by_text("Log Out", exact=False).first.count() > 0
            except Exception:
                continue
            if logged_in:
                send(t="answered", id=qid)
                if tab is not page:
                    tab.bring_to_front()
                return tab
        try:
            msg = _read(timeout=LOGIN_POLL_INTERVAL)
        except queue.Empty:
            continue
        if msg.get("id") != qid:
            continue
        if str(msg.get("value") or "").strip().lower() == "q":
            raise SystemExit("Stopped before anything was done on eForms.")
        try:
            page.get_by_text("Log Out", exact=False).first.wait_for(state="attached", timeout=5000)
        except Exception:
            emit("warn", "The browser is not logged in to eForms yet. Finish logging in, MFA included; "
                 "NFA Desk carries on once your eForms home page shows.")
            qid = question()
        else:
            send(t="answered", id=qid)
            return page


def run(atf, ui, job):
    send(t="phase", name="check")
    if not job.get("confirmed"):
        raise SystemExit("The batch wasn't confirmed")
    rows = atf.load_rows()
    want = [str(s).strip().upper() for s in job.get("serials") or []]
    index = {r["serial_number"].upper(): i for i, r in enumerate(rows)}
    missing = [s for s in want if s not in index]
    if missing or not want:
        raise SystemExit("Not in the inventory: " + ", ".join(missing) if missing else "Nothing to file")
    indices = [index[s] for s in want]
    force = bool(job.get("force"))
    probs = list(atf.settings_problems())
    probs += [f"{rows[i]['serial_number']} is {rows[i]['status']}" for i in indices
              if rows[i]["status"] in atf.SKIP and not force]
    probs += [p for i in indices for p in atf.nfa_row_problems(rows[i])]
    if probs:
        raise SystemExit("; ".join(probs))
    settings = ui._settings()
    today = date.today().strftime("%m/%d/%Y")
    individual = atf.applicant_type(settings) == "individual"
    send(t="phase", name="stamp")
    for i in ([] if individual else indices):  # individuals file without a 5320.23
        made = atf.stamp_all(rows[i], today)
        for n, (dest, missing_keys) in enumerate(made, 1):
            bad = missing_keys + atf._check_5320(dest, rows[i], today)
            if bad:
                who = f" (responsible person {n})" if n > 1 else ""
                raise SystemExit(f"5320.23{who} for {rows[i]['serial_number']}: {', '.join(bad)}")
        send(t="stamped", serial=rows[i]["serial_number"], people=len(made))
    for i in ([] if individual else indices):  # CLEO copies: optional, a problem never blocks filing
        for n, _dest, bad in atf.stamp_cleo_all(rows[i], today):
            if bad:
                who = f" (responsible person {n})" if n > 1 else ""
                emit("warn", f"CLEO copy{who} for {rows[i]['serial_number']}: {'; '.join(bad)}")
    send(t="phase", name="browser")
    opts = SimpleNamespace(dry=False, submit=True, auto_affirm=True, skip_ssn=not job.get("ssn"), capture=False,
                           force=force, cleo=True)
    before = {rows[i]["serial_number"]: (rows[i]["status"], rows[i]["application_number"]) for i in indices}
    try:
        atf.file_rows(rows, indices, opts)
    finally:
        send(t="phase", name="result")
        after = atf.load_rows()
        items = [{"serial": r["serial_number"], "status": r["status"], "application_number": r["application_number"]}
                 for r in after if r["serial_number"] in before]
        for item in items:
            old_status, old_number = before[item["serial"]]
            item["submitted"] = item["status"] == "filed" and (
                old_status != "filed" or bool(item["application_number"] and item["application_number"] != old_number))
        submitted = [item["serial"] for item in items if item["submitted"]]
        packets, later = [], 0
        if submitted and atf.cleo_packet_after_batch():
            packets = _packets(atf, submitted)
        elif submitted:
            later = len(atf.cleo_unpacked(after))
        send(t="result", items=items, packets=packets, cleo_later=later)
        try:
            atf.run_backups()
        except Exception as e:
            emit("warn", f"Backup: {str(e).splitlines()[0]}")


def _yes(text):
    return ask(f"{text} [y/N] ").strip().lower() == "y"


def _packets(atf, serials):
    out = []
    try:
        for n, path, apps, miss in atf.cleo_packets(serials):
            out.append({"person": n, "path": str(path) if path else "", "applications": apps, "missing": list(miss)})
    except Exception as e:  # never changes a filing result
        emit("warn", f"The CLEO packet couldn't be made ({str(e).splitlines()[0]}): Advanced > Make CLEO packets.")
    return out


def practice(atf, ui, job):
    """Fill one queued row in eForms and stop before signing (submit=False): nothing is submitted."""
    send(t="phase", name="check")
    if not job.get("confirmed"):
        raise SystemExit("Not confirmed")
    probs = atf.settings_problems()
    if probs:
        raise SystemExit("; ".join(probs))
    rows = atf.load_rows()
    want = str(job.get("serial") or "").strip().upper()
    i = next((i for i, r in enumerate(rows) if r["serial_number"].upper() == want and r["status"] not in atf.SKIP), None)
    if i is None:
        raise SystemExit("Pick a queued item")
    if atf.applicant_type(ui._settings()) == "trust":
        send(t="phase", name="stamp")
        atf.stamp_all(rows[i], date.today().strftime("%m/%d/%Y"))
    send(t="phase", name="browser")
    try:
        atf.file_rows(rows, [i], SimpleNamespace(dry=False, submit=False, auto_affirm=True, skip_ssn=True, capture=False))
    finally:
        send(t="phase", name="result")
        send(t="result", items=[], packets=[], cleo_later=0)


def _approved(items):
    return [{"serial": r["serial"] or "?", "caliber": r["caliber"], "overall_length": r["overall_length"],
             "approved": r["approval_date"], "notes": list(notes)} for r, notes in items]


def _drop_by_hand(atf, records):
    """An SBR etc. marked approved by hand (engine.py mark_approved) has no eForm ID, so record_sbrs adds the real
    approval as a second row: drop the hand-made one."""
    if atf.server_settings():
        return
    found = {(r["serial"].strip().upper(), " ".join(r["type"].upper().split()))
             for r in records if r["approved"] and r["eform_id"] and atf.is_other_nfa(r)}
    rows = atf.load_sbrs()
    keep = [r for r in rows if r["eform_id"] or (r["serial_number"].upper(), r["type"].upper()) not in found]
    if len(keep) != len(rows):
        atf.save_sbrs(keep)


def approvals(atf, ui, job):
    """Check approvals, as the menu does it: read-only in eForms; recording an import or forms filed by hand asks."""
    if not job.get("confirmed"):
        raise SystemExit("Not confirmed")
    send(t="phase", name="browser")
    others, in_process = [], []
    found, problems = atf.fetch_approved(others, in_process)
    send(t="phase", name="result")
    records, more = atf.read_approved(found)
    rejected, more_rejected = atf.read_approved(others)
    submitted, more_submitted = atf.read_approved(in_process)
    more += more_rejected + more_submitted
    rep = atf.approval_report(records, atf.load_rows(), atf.load_trust())
    updated, added = atf.apply_approvals(records)
    nrep = atf.not_approved_report(rejected, atf.load_rows())
    marked = atf.record_disapprovals([row["serial_number"] for row, _ in nrep["disapproved"]])
    irep = atf.in_process_report(submitted, atf.load_rows())
    todo = irep["unknown"] + [rec for _row, rec in irep["queued"]]
    recorded = []
    if todo and _yes(f"Record the {len(todo)} item(s) already submitted on eForms "
                     f"({', '.join(r['serial'] for r in todo[:6])}{', …' if len(todo) > 6 else ''}) as filed?"):
        recorded = atf.record_in_process(todo)
    if rep["unknown"] and _yes(f"Add the {len(rep['unknown'])} approved suppressor(s) that aren't in your records "
                               f"({', '.join(r['serial'] for r, _ in rep['unknown'][:6])}) to your inventory?"):
        more_updated, added = atf.apply_approvals(records, import_unknown=True)
        updated += more_updated
    new_nfa = atf.record_sbrs(records)
    _drop_by_hand(atf, records)
    misread = atf.drop_misread_nfa(records)
    sent = atf.send_approval_pdfs(records) if atf.server_settings() else 0
    waiting = [r["serial_number"] for r in atf.approval_report(records, atf.load_rows(), atf.load_trust())["waiting"]
               if r["serial_number"] not in marked]
    alerts = ([f"serial {s} is on more than one approved Form 1" for s in rep["duplicates"]]
              + [f"serial {s} is on more than one submitted/in process Form 1 (filed twice? see eForms)" for s in irep["duplicates"]]
              + list(problems) + list(more))
    nfa = [{"type": " ".join(r["type"].upper().split())} for r in records if atf.is_other_nfa(r)]
    send(t="approvals", total=len(records), suppressors=sum(1 for r in records if "SILENCER" in r["type"].upper()),
         other_nfa=atf.nfa_counts(nfa) if nfa else "", unreadable=sum(rep["skipped"].values()),
         matched=_approved(rep["matched"]), differs=_approved(rep["differs"]), unknown=_approved(rep["unknown"]),
         disapproved=[{"serial": row["serial_number"], "caliber": row["caliber"], "filed": row["filed_date"],
                       "status": rec["status"].lower()} for row, rec in nrep["disapproved"]],
         marked_disapproved=list(marked),
         correction=[row["serial_number"] for row, _ in nrep["correction"]],
         unsure=[row["serial_number"] for row, _ in nrep["unsure"]],
         pending_submitted=[row["serial_number"] for row, _ in irep["pending"]],
         recorded_filed=list(recorded), waiting=waiting, updated=len(updated), added=len(added), new_nfa=new_nfa,
         misread=misread, sent_to_server=sent, alerts=alerts)
    atf.run_backups()


def cleo_packets(atf, ui, job):
    """Advanced > Make CLEO packets for filed rows: 5320.23 CLEO copies re-stamped with each filed date; the Form 1
    copies come from eForms (read-only) when fetch is true and they aren't saved yet."""
    send(t="phase", name="check")
    rows = atf.load_rows()
    want = {str(s).strip().upper() for s in job.get("serials") or []}
    picked = [r for r in rows if r["serial_number"].upper() in want and r["status"] in ("filed", "pending")]
    if not picked:
        raise SystemExit("Pick filed items")
    send(t="phase", name="stamp")
    for r in picked:
        if r["filed_date"]:
            for n, _dest, bad in atf.stamp_cleo_all(r, r["filed_date"]):
                if bad:
                    emit("warn", f"CLEO copy ({'you' if n == 1 else f'responsible person {n}'}) for {r['serial_number']}: {'; '.join(bad)}")
    need = {r["serial_number"]: r["filed_date"] for r in picked if not atf._form1_cleo_path(r["serial_number"]).is_file()}
    if need and job.get("fetch"):
        send(t="phase", name="browser")
        _got, bad = atf.fetch_cleo_form1s(need)
        for b in bad:
            emit("warn", b)
    send(t="phase", name="result")
    send(t="result", items=[], packets=_packets(atf, [r["serial_number"] for r in picked]), cleo_later=0)


JOBS = {"file": run, "practice": practice, "approvals": approvals, "cleo_packets": cleo_packets}


def main(argv):
    global OUT
    root = Path(argv[1]).resolve()
    sys.stdout = sys.stderr  # print() from the engine or Playwright must not corrupt the event stream
    os.chdir(root)
    sys.path.insert(0, str(root / "src"))
    try:
        if os.environ.get("NFADESK_STOP_FILE"):
            from stopwatch import start
            start(os.environ["NFADESK_STOP_FILE"])
        job = _read()
        import atf  # noqa: E402
        import ui  # noqa: E402
        atf.emit, atf.ask = emit, ask
        original = atf._wait_for_login
        atf._wait_for_login = lambda page, prompt: wait_for_login(page, prompt, original)
        job_fn = JOBS.get(job.get("job") or "file")
        if job_fn is None:
            raise SystemExit("Unknown job")
        job_fn(atf, ui, job)
    except KeyboardInterrupt:
        send(t="error", message="Stopped. The browser was logged out and closed.")
    except SystemExit as e:
        if e.code not in (None, 0):
            send(t="error", message=str(e.code) if isinstance(e.code, str) else "Stopped")
    except Exception as e:
        msg = str(e).strip().splitlines()[0] if str(e).strip() else type(e).__name__
        send(t="error", message=re.sub(r"\s+", " ", msg))


if __name__ == "__main__":
    main(sys.argv)
