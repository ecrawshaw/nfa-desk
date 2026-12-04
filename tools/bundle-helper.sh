#!/bin/bash
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
checkout="${EFORMS_HELPER:-$root/../eforms-form1}"
ref="${EFORMS_HELPER_REF:-presets}"
destination="$1"
version="$2"
commit="$(git -C "$checkout" rev-parse --verify --end-of-options "$ref^{commit}")"
stage="$(mktemp -d "$(dirname "$destination")/.helper.XXXXXX")"
trap 'rm -rf "$stage"' EXIT

git -C "$checkout" archive "$commit" -- . \
    ':(exclude,glob,icase)**/tests/**' ':(exclude,glob,icase)**/docs/**' \
    ':(exclude,icase)data' ':(exclude,icase)forms' ':(exclude,icase)out' ':(exclude,icase)files' \
    ':(exclude,icase).venv' ':(exclude,icase).uv' ':(exclude,icase).browser-profile' \
    ':(exclude,glob,icase).nfa-desk-*' | tar -xf - -C "$stage"
if [[ -n "$(find "$stage" -type l -print -quit)" ]]; then
    printf 'The helper archive contains a symbolic link.\n' >&2
    exit 1
fi
# Git archives contain the stored LF bytes. Restore the helper's *.cmd checkout line endings.
find "$stage" -type f -iname '*.cmd' -exec perl -pi -e 's/\r?\n/\r\n/g' {} +
printf '{"helperCommit":"%s","appVersion":"%s"}\n' "$commit" "$version" > "$stage/.nfa-desk-bundle"
chmod 755 "$stage"
rm -rf "$destination"
mv "$stage" "$destination"
