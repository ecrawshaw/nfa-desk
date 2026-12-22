#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"

configuration="${CONFIGURATION:-release}"
# Map this folder to /nfa-desk so the binary carries no local paths (user name, home folder).
prefix=(-Xswiftc -file-prefix-map -Xswiftc "$PWD=/nfa-desk" -Xcc "-ffile-prefix-map=$PWD=/nfa-desk")
swift build -c "$configuration" --build-system native --disable-sandbox --cache-path .cache --config-path .config --security-path .security "${prefix[@]}"
bin_dir="$(swift build -c "$configuration" --build-system native --show-bin-path --cache-path .cache --config-path .config --security-path .security "${prefix[@]}")"
app="$PWD/dist/NFA Desk.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" .build/AppIcon.iconset
chmod -R u+w "$app"
cp "$bin_dir/NFADesk" "$app/Contents/MacOS/NFADesk"
[[ "$configuration" == release ]] && strip -S "$app/Contents/MacOS/NFADesk"  # debug-map entries name local object files
cp Info.plist "$app/Contents/Info.plist"
cp Resources/snapshot.py Resources/session.py Resources/gui_bridge.py Resources/engine.py Resources/filing.py "$app/Contents/Resources/"
bash tools/bundle-helper.sh "$app/Contents/Resources/helper" "$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' Info.plist)"
cp LICENSE-eforms-form1.txt "$app/Contents/Resources/LICENSE-eforms-form1.txt"
cp .build/checkouts/SwiftTerm/LICENSE "$app/Contents/Resources/LICENSE-SwiftTerm.txt"
for bundle in "$bin_dir/"*.bundle; do
    if [[ -d "$bundle" ]]; then
        ditto "$bundle" "$app/Contents/Resources/$(basename "$bundle")"
    fi
done
swift -module-cache-path "$PWD/.build/IconModuleCache" tools/make-icon.swift "$PWD/.build/AppIcon.iconset"
iconutil -c icns .build/AppIcon.iconset -o "$app/Contents/Resources/AppIcon.icns"
codesign --force --deep --sign - "$app"
codesign --verify --deep --strict "$app"
ditto -c -k --sequesterRsrc --keepParent "$app" "$PWD/dist/NFA-Desk-Mac.zip"
printf '\nBuilt app: %s\n' "$app"
