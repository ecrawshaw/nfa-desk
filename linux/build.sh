#!/bin/bash
# Builds the Linux packages: dist/NFA-Desk-Linux-x64-beta.tar.gz and dist/NFA-Desk-Linux-arm64-beta.tar.gz.
# The app is the Avalonia app in windows/src (the same code as the Windows app); see linux/PORTING.md.
#   linux/build.sh            both architectures
#   linux/build.sh x64        one architecture (x64 or arm64)
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
project="$root/windows/src/NFADesk/NFADesk.csproj"
# .NET 10 SDK: $DOTNET, else ~/.dotnet/dotnet (the official installer's default), else dotnet on PATH.
dotnet="${DOTNET:-$HOME/.dotnet/dotnet}"
[[ -x "$dotnet" ]] || dotnet="$(command -v dotnet || true)"
[[ -n "$dotnet" ]] || { printf 'The .NET 10 SDK is not installed (see linux/PORTING.md).\n' >&2; exit 1; }
architectures=("${@:-x64 arm64}")
read -r -a architectures <<< "${architectures[*]}"
stage="$(mktemp -d "${TMPDIR:-/tmp}/nfa-desk-linux.XXXXXX")"
trap 'rm -rf "$stage"' EXIT

# The icon is linux/nfa-desk.png (256 px), drawn on a Mac by:
#   swift tools/make-icon.swift --png 256 linux/nfa-desk.png
icon="$root/linux/nfa-desk.png"

version="$("$dotnet" msbuild "$project" -p:Configuration=Release -getProperty:Version)"
bash "$root/tools/bundle-helper.sh" "$stage/helper" "$version"

package_notices() {
    local assets="$1" name="$2" version directory notice
    shift 2
    version="$(awk -F'"' -v name="$name" 'index($2, name "/") == 1 { print substr($2, length(name) + 2); exit }' "$assets")"
    [[ -n "$version" ]] || return 0
    directory="$packages/$(printf '%s' "$name" | tr '[:upper:]' '[:lower:]')/$version"
    printf '\n\n%s %s\n\n' "$name" "$version"
    for notice in "$@"; do
        [[ -f "$directory/$notice" ]] && { cat "$directory/$notice"; printf '\n'; }
    done
}

mkdir -p "$root/dist"
for arch in "${architectures[@]}"; do
    case "$arch" in x64|arm64) ;; *) printf 'Unknown architecture: %s (use x64 or arm64)\n' "$arch" >&2; exit 1 ;; esac
    rid="linux-$arch"
    out="$stage/$arch/nfa-desk"
    "$dotnet" publish "$project" -c Release -r "$rid" --self-contained -p:PublishSingleFile=true \
        -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o "$stage/$arch/publish"
    # Asked after publish: before the first restore (a fresh clone) the package folder is not known yet.
    packages="$("$dotnet" msbuild "$project" -getProperty:NuGetPackageRoot)"
    packages="${packages:-${NUGET_PACKAGES:-$HOME/.nuget/packages}}"
    mkdir -p "$out"
    # The single-file app can be renamed; a name without a space suits Linux shells and .desktop files.
    mv "$stage/$arch/publish/NFA Desk" "$out/nfa-desk"
    chmod 755 "$out/nfa-desk"
    cp -R "$stage/$arch/publish/Resources" "$out/Resources"
    cp -R "$stage/helper" "$out/helper"
    cp "$icon" "$out/nfa-desk.png"
    cp "$root/linux/install.sh" "$root/linux/nfa-desk.desktop.in" "$root/linux/README.txt" "$out/"
    chmod 755 "$out/install.sh"
    cp "$root/LICENSE-eforms-form1.txt" "$out/"

    assets="$(dirname "$project")/obj/project.assets.json"
    runtime_version="$("$dotnet" msbuild "$project" -t:ProcessFrameworkReferences \
        -p:RuntimeIdentifier="$rid" -p:SelfContained=true -getItem:RuntimePack |
        awk -F'"' -v want="Microsoft.NETCore.App.Runtime.$rid" '/"Identity":/ { package = $4 } /"NuGetPackageVersion":/ && package == want { print $4 }')"
    runtime="$packages/microsoft.netcore.app.runtime.$rid/$runtime_version"
    {
        cat "$root/windows/THIRD-PARTY-NOTICES.txt"
        printf '\n\n.NET runtime %s\n\n' "$runtime_version"
        cat "$runtime/LICENSE.TXT" "$runtime/THIRD-PARTY-NOTICES.TXT"
        package_notices "$assets" CommunityToolkit.Mvvm License.md
        package_notices "$assets" SkiaSharp.NativeAssets.Linux LICENSE.txt THIRD-PARTY-NOTICES.txt
        package_notices "$assets" HarfBuzzSharp.NativeAssets.Linux LICENSE.txt THIRD-PARTY-NOTICES.txt
    } > "$out/THIRD-PARTY-NOTICES.txt"

    archive="$root/dist/NFA-Desk-Linux-$arch-beta.tar.gz"
    # Owner shown as root:root in the archive. GNU tar (Linux) and bsdtar (macOS) spell this differently.
    if tar --version 2>/dev/null | grep -q 'GNU tar'; then
        tar --owner=0 --group=0 --numeric-owner -czf "$archive.tmp" -C "$stage/$arch" nfa-desk
    else
        COPYFILE_DISABLE=1 tar --no-xattrs --uid 0 --gid 0 --uname root --gname root -czf "$archive.tmp" -C "$stage/$arch" nfa-desk
    fi
    mv -f "$archive.tmp" "$archive"
    printf '\nBuilt app package: %s\n' "$archive"
done
