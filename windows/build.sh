#!/bin/bash
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
project="$root/windows/src/NFADesk/NFADesk.csproj"
dotnet="$HOME/.dotnet/dotnet"
stage="$(mktemp -d "${TMPDIR:-/tmp}/nfa-desk-windows.XXXXXX")"
trap 'rm -rf "$stage"' EXIT

"$dotnet" publish "$project" -c Release -r win-x64 --self-contained -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o "$stage/publish"

assets="$(dirname "$project")/obj/project.assets.json"
version="$("$dotnet" msbuild "$project" -p:Configuration=Release -p:RuntimeIdentifier=win-x64 -getProperty:Version)"
bash "$root/tools/bundle-helper.sh" "$stage/publish/helper" "$version"
packages="$("$dotnet" msbuild "$project" -getProperty:NuGetPackageRoot)"
runtime_version="$("$dotnet" msbuild "$project" -t:ProcessFrameworkReferences \
    -p:RuntimeIdentifier=win-x64 -p:SelfContained=true -getItem:RuntimePack |
    awk -F'"' '/"Identity":/ { package = $4 } /"NuGetPackageVersion":/ && package == "Microsoft.NETCore.App.Runtime.win-x64" { print $4 }')"
runtime="$packages/microsoft.netcore.app.runtime.win-x64/$runtime_version"

package_notices() {
    local name="$1" version directory notice
    shift
    version="$(awk -F'"' -v name="$name" 'index($2, name "/") == 1 { print substr($2, length(name) + 2); exit }' "$assets")"
    directory="$packages/$(printf '%s' "$name" | tr '[:upper:]' '[:lower:]')/$version"
    printf '\n\n%s %s\n\n' "$name" "$version"
    for notice in "$@"; do
        cat "$directory/$notice"
        printf '\n'
    done
}

cp "$root/LICENSE-eforms-form1.txt" "$stage/publish/"
{
    cat "$root/windows/THIRD-PARTY-NOTICES.txt"
    printf '\n\n.NET runtime %s\n\n' "$runtime_version"
    cat "$runtime/LICENSE.TXT" "$runtime/THIRD-PARTY-NOTICES.TXT"
    package_notices CommunityToolkit.Mvvm License.md
    package_notices Avalonia.Angle.Windows.Natives LICENSE
    package_notices SkiaSharp.NativeAssets.Win32 LICENSE.txt THIRD-PARTY-NOTICES.txt
    package_notices HarfBuzzSharp.NativeAssets.Win32 LICENSE.txt THIRD-PARTY-NOTICES.txt
} > "$stage/publish/THIRD-PARTY-NOTICES.txt"

(
    cd "$stage/publish"
    zip -q -r "$stage/NFA-Desk-Windows.zip" 'NFA Desk.exe' Resources helper LICENSE-eforms-form1.txt THIRD-PARTY-NOTICES.txt
)
mkdir -p "$root/dist"
mv -f "$stage/NFA-Desk-Windows.zip" "$root/dist/NFA-Desk-Windows.zip"
printf '\nBuilt app package: %s\n' "$root/dist/NFA-Desk-Windows.zip"
