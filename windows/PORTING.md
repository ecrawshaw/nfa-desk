# NFA Desk for Windows: porting contract

NFA Desk for Windows is a port of the Mac app (`../Sources/NFADesk`, SwiftUI) to **Avalonia 11 on .NET 10 (C#)**.
The Mac app is the specification: same features, same screens, same wording, same safety rules. Where this file and
the Swift code disagree, ask; do not guess.

## Layout

```
windows/
  NFADesk.Windows.sln
  src/NFADesk/            Avalonia app (net10.0, OutputType WinExe, AssemblyName "NFA Desk")
    Core/                 non-UI code: engine calls, models, process sessions, parsers, run logs, setup state
    ViewModels/           CommunityToolkit.Mvvm view models
    Views/                .axaml views
  tests/NFADesk.Tests/    xUnit tests (port of ../Tests/NFADeskTests plus new ones)
  build.sh                publish win-x64 (self-contained, single file) and zip to ../dist/NFA-Desk-Windows.zip
```

- Shared Python: `../Resources/*.py` is the one copy. The csproj links those files into the output folder
  (`Resources/` next to the exe). Never fork them into `windows/`.
- Packages: Avalonia (Fluent theme), CommunityToolkit.Mvvm, xUnit. Keep dependencies to that unless there is a
  clear need; record any addition and its licence in this file.
- The SDK is `~/.dotnet/dotnet` on the Mac (official SDK 10.0.402). Never use Homebrew dotnet.

## Runs on Mac too (for testing)

Windows is the target, but the app must also build and run on macOS, because there is no Windows machine yet.
Everything platform-specific goes behind one small class (`Core/Platform.cs`):

| Thing | Windows | macOS (test only) |
|---|---|---|
| Helper Python | `<helper>\.venv\Scripts\python.exe` | `<helper>/.venv/bin/python` |
| Install dependencies | `cmd.exe /c install.cmd` | `/bin/bash install.sh` |
| Classic helper (terminal) | new console window running `atf.cmd` | Terminal.app running `atf` |
| Open file / folder | `explorer` / `Process.Start(UseShellExecute)` | `open` |
| Reveal file | `explorer /select,<path>` | `open -R` |
| Settings store | `%APPDATA%\NFA Desk\settings.json` | `~/Library/Application Support/NFA Desk Windows/settings.json` |
| Managed helper | `%LOCALAPPDATA%\NFA Desk\helper` | `~/Library/Application Support/NFA Desk/helper` |
| Run logs | `%LOCALAPPDATA%\NFA Desk\Logs` | same place the Mac app's RunLog uses, under a `Windows` subfolder |

## Bundled helper and workspace

`build.sh` ships `helper/` alongside `NFA Desk.exe`. It uses `git archive` from `../eforms-form1` at `presets`
by default. `EFORMS_HELPER` and `EFORMS_HELPER_REF` can override the source. The archive excludes tests, docs,
personal folders and environments. `helper/.nfa-desk-bundle` identifies a packaged helper and records
`helperCommit` and `appVersion`.

The app uses the managed copy as its workspace. Startup syncs changed bundles and repairs missing code files.
`.nfa-desk-manifest` records owned files, `.nfa-desk-managed` disables the helper's updater, and a pending manifest
allows interrupted syncs to resume. Sync preserves existing records, browser data, the virtual environment and
other unowned files. It refuses paths that escape the folder or collide with unowned files.

If the managed workspace has no `data/trust.yaml`, the app looks for it in the previously selected workspace and
then in nearby helper folders. Migration copies missing files from `data/`, `forms/`, `out/` and `.browser-profile/`
and keeps the original workspace. **Open data folder** in Settings opens the managed copy. Unbundled development
builds still honor `EFORMS_WORKSPACE`, the saved folder and nearby discovery. **Debug → Use another helper folder…**
opens the old picker and switches the current session of a packaged build.

## Stopping a run (the one protocol change)

The Mac app stops runs with SIGINT, which makes the helper log out of eForms and close the browser. Windows has no
SIGINT for a child process without a console. So the Python scripts get a portable stop:

- The app sets `NFADESK_STOP_FILE=<temp path>` in the child's environment. To stop, it creates that file.
- `../Resources/stopwatch.py` (new, tiny): a daemon thread polls the path every 0.25 s and calls
  `_thread.interrupt_main()` once when it appears. `filing.py` and `gui_bridge.py` start it at the top of `main`
  when the variable is set. The result is the same `KeyboardInterrupt` SIGINT gives, so logout still happens.
- The Mac app keeps using SIGINT; nothing changes for it. Python tests cover the stop file.
- If the child has not exited 30 s after the stop file, the app shows "Still stopping…" and offers Force quit
  (`Process.Kill(entireProcessTree: true)`), with a warning that eForms may still be logged in.
- Closing stdin is still the "app went away" signal, as now.

## Safety rules (must hold exactly as on the Mac)

- The app never asks for, stores or types the eForms login, the emailed code, the PIN or an SSN. The person types them
  in the browser window the helper opens.
- Filing confirm: a filing plan to review first; the confirm button is not the default button, is disabled for a
  short delay, and re-filing needs its own acknowledgement (`FilingConfirmation` in `FilingWizard.swift`).
- An interrupted run is never shown as a filed application (`Models.swift`).
- The app can't close while a browser run is active (`AppDelegate.canClose`): same dialogs and wording.
- Engine writes go through `engine.py`. Startup manages packaged helper code and copies existing records during migration.

## Testing

- `~/.dotnet/dotnet test windows/NFADesk.Windows.sln` must pass. Port every Swift test in `../Tests/NFADeskTests`.
- UI smoke runs use a throwaway Git archive with made-up records from the helper's test fixtures and a symlink to
  its `.venv`. Launch an unbundled development build with `EFORMS_WORKSPACE=<copy>`. Keep the live helper checkout
  out of test workspaces and migration sources.
- Never start a real filing, practice or approvals run (they open eForms). Use the run preview (fake data) and the
  parser tests instead.
- On macOS, run the optional preset smoke tests with
  `NFADESK_TEST_HELPER="$PWD/../eforms-form1" ~/.dotnet/dotnet test windows/NFADesk.Windows.sln`.
  The helper checkout must have the test dependencies in its `.venv`. The tests run `make-fixture.sh` for each
  case and open only the resulting temporary workspaces.

## Work rules for agents

- Only touch the files you were given. Don't edit `../Sources`, `../Tests/NFADeskTests` or anything outside
  `windows/`, except `../Resources/stopwatch.py`, the two-line hooks in `filing.py`/`gui_bridge.py` and their tests,
  when your task says so.
- Don't commit. Leave a short report at the end: what was ported, what was left out, what is untested on Windows.
- Plain, short UI text, matching the Mac app's wording.

## Phase 1 build and smoke run

Build the Windows archive from the repository root with `windows/build.sh`. It publishes a self-contained
win-x64 `NFA Desk.exe` with bundled native libraries and puts `helper/`, the shared `Resources/*.py`,
`LICENSE-eforms-form1.txt` and `THIRD-PARTY-NOTICES.txt` alongside it in the ZIP.
The inventory table uses Avalonia's MIT-licensed `Avalonia.Controls.DataGrid` package. The test project
uses the MIT-licensed Microsoft.NET.Test.Sdk and xUnit Visual Studio adapter to run xUnit with `dotnet test`.
It also uses MIT-licensed `Avalonia.Headless` for UI regression tests.

On an Apple Silicon Mac, run from Terminal in the signed-in desktop session. From the repo root, set
`fixture` to the absolute path of a throwaway helper copy prepared as described above.

```bash
test -f "$fixture/src/ui.py" && test -x "$fixture/.venv/bin/python" &&
    EFORMS_WORKSPACE="$fixture" "$HOME/.dotnet/dotnet" run \
        --project windows/src/NFADesk/NFADesk.csproj --configuration Debug --runtime osx-arm64
```

Check the inventory board and quit. The smoke workspace can be made by archiving only the helper's tracked
source, launchers, config and fixtures, linking its `.venv`, and seeding the scratch `data/` with
`tests/conftest.py`'s `fake_settings()` and `queue()`. If Avalonia reports a display-link error from
a background shell, launch in the logged-in graphics session. Clear `NO_COLOR` when running the Python
suite so the ANSI output test can see the console colours.

The managed sessions share the stop-file lifecycle. The helper's platform installer scripts currently have
no stop-file reader, so a stuck installation can be force-quit after the same grace period. The classic
helper runs in its own console and uses that console's interrupt controls. Window sizing, keyboard gestures,
the file picker, console launch and process-tree termination still need verification on Windows.
