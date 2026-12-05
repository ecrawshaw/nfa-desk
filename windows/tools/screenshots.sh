#!/bin/bash
# Renders the Windows app's screens to PNGs on this Mac with made-up data (see tools/Screenshots).
# Set NFADESK_SHOTS_THEME=dark for dark mode.
#   windows/tools/screenshots.sh [out dir]   (default: $TMPDIR/nfa-screens); helper = $EFORMS_HELPER or ../eforms-form1
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
out="${1:-${TMPDIR:-/tmp}/nfa-screens}"
work="$(mktemp -d "${TMPDIR:-/tmp}/nfa-shots.XXXXXX")"
trap 'rm -rf "$work"' EXIT
bash "$here/make-fixture.sh" "${EFORMS_HELPER:-$here/../../../eforms-form1}" "$work/helper" >/dev/null
mkdir -p "$work/app"
"${DOTNET:-$HOME/.dotnet/dotnet}" run --project "$here/Screenshots/Screenshots.csproj" -c Release -- "$work/helper" "$out" "$work/app"
