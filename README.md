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
- **Your own presets:** New preset on the Presets page (name, models, overall lengths, calibers); Edit or Delete
  yours. They're saved in `data/presets/`; editing a shared preset saves your copy, which replaces it.
- **Debug menu** has the classic helper in a terminal, a preview of the run screen with made-up data, and
  **Use another helper folder…** for the current session of a bundled build.

## Setup

Open NFA Desk and click **Install Dependencies** on first launch. The bundled helper installs Python and Chromium
for use from your workspace. **Open data folder** in Settings opens `~/Library/Application Support/NFA Desk/helper`.
App updates refresh the helper code and preserve your records and Python environment.

If NFA Desk finds records in your previously selected or nearby eforms-form1 folder, it copies them into the
managed workspace on first use and keeps the original folder as a backup.

## Build

Requires Xcode or the Xcode command-line tools with Swift 6 or later, and a checkout of
[ecrawshaw/eforms-form1](https://github.com/ecrawshaw/eforms-form1/tree/presets). The build archives `presets`
from `../eforms-form1` by default. Set `EFORMS_HELPER` or `EFORMS_HELPER_REF` to change the source.

```sh
bash build-app.sh
```

This downloads the pinned SwiftTerm dependency, builds for this Mac's architecture, makes the icon, signs the app
ad hoc, and writes `dist/NFA Desk.app` and `dist/NFA-Desk-Mac.zip`. To use it on other Macs, sign it with your own
Developer ID and notarize it. App Sandbox is off on purpose, so the helper can run Python and Chromium and use the
workspace.

## Windows and Linux

The Windows and Linux apps are one Avalonia (.NET) app in `windows/`, a port of this Mac app with the same screens
and safety rules. Build the Windows zip with `windows/build.sh` and the Linux packages with `linux/build.sh`
(both need the official .NET 10 SDK in `~/.dotnet`). See `windows/PORTING.md` and `linux/PORTING.md`.

Linux (beta, lightly tested): download `NFA-Desk-Linux-x64-beta.tar.gz` (or `-arm64-beta`), unpack it and run `./install.sh` for a menu entry, or
run `./nfa-desk` in place. The package's README.txt has the details.

## Tests

```sh
swift test --build-system native --disable-sandbox --cache-path .cache --config-path .config --security-path .security
<eforms-form1>/.venv/bin/python -m pytest -q Tests
```

The Python tests cover the app's helper scripts (`Resources/*.py`) using the helper's test sandbox and made-up
records. Set `EFORMS_HELPER` to a temporary Git archive with `tests/` included to keep the suite away from the
live checkout's records. The suite looks for `../eforms-form1` when the environment variable is unset.

For unbundled development runs, set `EFORMS_WORKSPACE` to a temporary helper workspace. In the packaged app,
choose **Debug → Use another helper folder…** to switch workspaces for the current session.

## Credits

Built on [SK360/eforms-form1](https://github.com/SK360/eforms-form1) (MIT, license in `LICENSE-eforms-form1.txt`),
with the terminal from [SwiftTerm](https://github.com/migueldeicaza/SwiftTerm) (MIT). Both licenses ship inside the
app.
