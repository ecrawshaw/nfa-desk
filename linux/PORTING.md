# NFA Desk for Linux (beta)

Linux uses the Windows app's code: the Avalonia app in `../windows/src/NFADesk` runs on Linux unchanged apart from
the platform layer. There is no separate Linux source tree. `windows/PORTING.md` is the contract for both.

## Platform differences (`Core/Platform.cs`, `HostOS.Linux`)

| Thing | Linux |
|---|---|
| Settings store | `$XDG_CONFIG_HOME/NFA Desk/settings.json` (`~/.config`) |
| Managed helper | `$XDG_DATA_HOME/NFA Desk/helper` (`~/.local/share`) |
| Run logs | `$XDG_DATA_HOME/NFA Desk/Logs` |
| Helper Python | `<helper>/.venv/bin/python` |
| Install dependencies | `/bin/bash install.sh` (the helper's own installer supports Linux, including Chromium's libraries via apt) |
| Classic helper (terminal) | first terminal found on PATH: x-terminal-emulator, gnome-terminal, kgx, ptyxis, konsole, xfce4-terminal, mate-terminal, tilix, alacritty, kitty, wezterm, foot, xterm |
| Open file / folder | `xdg-open` |
| Reveal file | `xdg-open` on the containing folder (there is no portable "select this file") |
| Labels | "Show in Files", "this computer" |
| Font | bundled Inter (Avalonia's default font on Linux varies by distribution) |
| Window class | `nfa-desk`, matching `StartupWMClass` in the desktop entry |

Special folders are read with `SpecialFolderOption.DoNotVerify`. Without it .NET returns an empty string for a
folder that doesn't exist yet (a fresh account may have no `~/.local/share`), and the paths would become relative to
the current directory.

Stopping a run uses the stop file (`NFADESK_STOP_FILE`), the same as on Windows.

## Build and test from source (on Linux)

Needs git, curl, bash and perl (standard on Ubuntu and most distributions).

```sh
# 1. The .NET 10 SDK, for this user only (Microsoft's installer; no sudo):
curl -fsSL https://dot.net/v1/dotnet-install.sh -o dotnet-install.sh
bash dotnet-install.sh --channel 10.0          # installs to ~/.dotnet

# 2. This branch and the helper, side by side:
git clone -b linux-port https://github.com/ecrawshaw/nfa-desk.git
git clone -b presets https://github.com/ecrawshaw/eforms-form1.git

# 3. Build your architecture (x64 or arm64; no argument builds both):
cd nfa-desk
linux/build.sh x64                             # writes dist/NFA-Desk-Linux-x64-beta.tar.gz

# 4. Unpack and run, or install:
mkdir -p ~/nfa-desk-test && tar -xzf dist/NFA-Desk-Linux-x64-beta.tar.gz -C ~/nfa-desk-test
~/nfa-desk-test/nfa-desk/nfa-desk               # or: ~/nfa-desk-test/nfa-desk/install.sh
```

Then follow the package's README.txt. Report problems at https://github.com/ecrawshaw/nfa-desk/issues, with
`~/.local/share/NFA Desk/Logs/crash.log` if the app crashed.

## Package

`linux/build.sh [x64|arm64]` publishes self-contained single-file builds for `linux-x64` and `linux-arm64` and
writes `dist/NFA-Desk-Linux-<arch>-beta.tar.gz`, containing one `nfa-desk/` folder:

- `nfa-desk`: the app (the published `NFA Desk` executable, renamed)
- `Resources/`: the shared Python scripts from `../Resources`
- `helper/`: the bundled eforms-form1 helper (`tools/bundle-helper.sh`)
- `install.sh`: per-user install with no sudo: app in `~/.local/opt/nfa-desk`, desktop entry and icon in
  `~/.local/share`, `~/.local/bin/nfa-desk` link; `--uninstall` removes them and keeps the records
- `nfa-desk.desktop.in`, `nfa-desk.png` (256 px, committed as `linux/nfa-desk.png`; redraw it on a Mac with
  `swift tools/make-icon.swift --png 256 linux/nfa-desk.png`), `README.txt`, licences and notices

Flatpak and Snap are not used: their sandboxes get in the way of the helper, its browser and the data folder.

## Tested

- Ubuntu 24.04 arm64, under Xvfb, in a throwaway home folder: first launch with no `~/.local/share`,
  bundled helper sync, `install.sh` (Python packages and Chromium), a visible Chromium window, the inventory board
  with demo data, the desktop entry (`desktop-file-validate`), install and uninstall.
- Not yet tested: x64, Wayland sessions, a filing run against eForms, distributions other than Ubuntu.
