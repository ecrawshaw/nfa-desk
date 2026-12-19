#!/bin/sh
# Installs NFA Desk for this user only (no sudo): the app goes to ~/.local/opt/nfa-desk, a menu entry and icon go to
# ~/.local/share, and a `nfa-desk` command goes to ~/.local/bin.
#   ./install.sh               install or update
#   ./install.sh --uninstall   remove the app (your records in ~/.local/share/NFA Desk are kept)
set -e
here="$(cd "$(dirname "$0")" && pwd)"
data="${XDG_DATA_HOME:-$HOME/.local/share}"
app="$HOME/.local/opt/nfa-desk"
desktop="$data/applications/nfa-desk.desktop"
icon="$data/icons/hicolor/256x256/apps/nfa-desk.png"
link="$HOME/.local/bin/nfa-desk"

refresh() {
  command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database -q "$data/applications" 2>/dev/null || true
  command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q -t "$data/icons/hicolor" 2>/dev/null || true
}

if [ "${1:-}" = "--uninstall" ]; then
  rm -rf "$app"
  rm -f "$desktop" "$icon"
  [ -L "$link" ] && rm -f "$link"
  refresh
  echo "NFA Desk was removed. Your records and the helper are still in: $data/NFA Desk"
  echo "Delete that folder too only if you no longer need them."
  exit 0
fi

if [ "$here" != "$app" ]; then
  mkdir -p "$(dirname "$app")"
  rm -rf "$app.new"
  cp -R "$here" "$app.new"
  rm -rf "$app"
  mv "$app.new" "$app"
fi
chmod +x "$app/nfa-desk"
mkdir -p "$(dirname "$desktop")" "$(dirname "$icon")" "$(dirname "$link")"
cp "$app/nfa-desk.png" "$icon"
sed "s|@APP@|$app|g" "$app/nfa-desk.desktop.in" > "$desktop"
chmod 644 "$desktop"
ln -sf "$app/nfa-desk" "$link"
refresh
echo "NFA Desk is installed. Open it from your applications menu, or run: nfa-desk"
case ":$PATH:" in *":$HOME/.local/bin:"*) ;; *) echo "(~/.local/bin is not on your PATH; the menu entry still works.)" ;; esac
