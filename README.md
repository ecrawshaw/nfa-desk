# NFA Desk

A native macOS app (SwiftUI, macOS 14 or later) for managing and filing ATF eForms Form 1 applications with the
[eforms-form1](https://github.com/SK360/eforms-form1) helper. NFA Desk is the front end: the helper does the work,
from your records and 5320.23 stamping to the browser that fills eForms.

You always type your eForms login, the emailed code and your PIN yourself, in the browser window the helper opens.
The app never asks for them and never fills in SSNs.

## What it does

- **Inventory board:** every item in a column (Queued, Pending, Approved, Built), plus a "Needs attention" column
  when a run stopped part-way or ATF disapproved a form. There is also a table view, with search and a status filter.
  Select queued items to file them, do a practice run or remove them. Click a card to edit, remove, record the
  build or open the approval PDF.
- **Filing runs:** a filing plan to review first, with a deliberate confirm (no default button and a short delay;
  re-filing needs its own acknowledgement). Then the window becomes the run screen: each item's progress, the
  current step, "Your turn" cards for the browser steps, questions answered in place, and the read-back check of
  every field. Stop logs out cleanly. Practice runs, Check approvals and CLEO packets use the same screen.
- **Add items:** a single suppressor, a whole design pack from a preset (models, lengths and calibers filled in;
  keep the model names or use N/A), or an SBR, SBS or AOW.
- **Approvals, CLEO packets, Presets and Documents** pages, plus Settings (trust, responsible persons, CLEO,
  backups, updates) and Open on my phone.
- **Debug menu:** the classic helper in a terminal, and a preview of the run screen with made-up data.

## Setup

1. Get [eforms-form1](https://github.com/SK360/eforms-form1) (a Git checkout or a downloaded ZIP). It needs the
   preset and per-item model support from [SK360/eforms-form1#14](https://github.com/SK360/eforms-form1/pull/14)
   (branch `presets` of [ecrawshaw/eforms-form1](https://github.com/ecrawshaw/eforms-form1)) until that's merged.
2. Build and open NFA Desk (below). It finds the helper folder next to it, or you can choose it; the choice is
   remembered. If the app was installed under its old name, "eForms Form 1", the saved folder carries over.
3. Click **Install Dependencies** the first time: the helper's installer runs in the app.

NFA Desk doesn't bundle Python, Chromium, the filing engine or any records. It uses the helper folder's `.venv`,
records, saved documents and browser profile, so keep that folder in place.

## Build

Requires Xcode or the Xcode command-line tools, with Swift 6 or later:

```sh
bash build-app.sh
```

This downloads the pinned SwiftTerm dependency, builds for this Mac's architecture, makes the icon, signs the app
ad hoc, and writes `dist/NFA Desk.app` and `dist/NFA-Desk-Mac.zip`. To use it on other Macs, sign it with your own
Developer ID and notarize it. App Sandbox is off on purpose, so the helper can run Python and Chromium and use the
folder you chose.

## Tests

```sh
swift test --build-system native --disable-sandbox --cache-path .cache --config-path .config --security-path .security
<eforms-form1>/.venv/bin/python -m pytest -q Tests
```

The Python tests cover the app's helper scripts (`Resources/*.py`). Most of them run against an eforms-form1
checkout: `$EFORMS_HELPER`, or `../eforms-form1` next to this repo. Without one, only the standalone tests run. They
use the helper's own test sandbox: temporary folders with made-up records, never your real `data/`.

To try the UI on a copy of the helper, launch `Contents/MacOS/NFADesk` with `EFORMS_WORKSPACE` set to that copy.
The override isn't saved.

## Credits

Built on [SK360/eforms-form1](https://github.com/SK360/eforms-form1) (MIT, license in `LICENSE-eforms-form1.txt`),
with the terminal from [SwiftTerm](https://github.com/migueldeicaza/SwiftTerm) (MIT). Both licenses ship inside the
app.
