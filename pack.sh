#!/bin/bash
# Builds a zip of each mod in dist/, ready for a release. Set GamePath if the game isn't in the default macOS Steam folder.
set -euo pipefail
cd "$(dirname "$0")"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

dotnet build automate-item-filter/mod -v q --nologo --no-incremental -p:DebugType=none -p:OutputPath="$tmp/AutomateItemFilter/"
dotnet build mega-kegs/mod -v q --nologo --no-incremental -p:DebugType=none -p:OutputPath="$tmp/MegaKegs/"
dotnet build big-farm-join/mod -v q --nologo --no-incremental -p:DebugType=none -p:OutputPath="$tmp/BigFarmJoin/"
dotnet build smooth-tractor/mod -v q --nologo --no-incremental -p:DebugType=none -p:OutputPath="$tmp/SmoothTractor/"
cp -R greenhouse-colors/pack "$tmp/[CP] Greenhouse Colors"

pack() { # mod, its folder name in Mods, zip name
    local version zip
    version="$(sed -nE 's/.*"Version": "([^"]+)".*/\1/p' "$tmp/$2/manifest.json")"
    zip="$PWD/dist/$3-$version.zip"
    cp "$1/INSTALL.txt" LICENSE "$tmp/$2/"
    rm -f "$zip"
    (cd "$tmp" && zip -rqX "$zip" "$2" -x '*.DS_Store')
    echo "$zip"
}
mkdir -p dist
pack automate-item-filter AutomateItemFilter AutomateItemFilter
pack greenhouse-colors "[CP] Greenhouse Colors" GreenhouseColors
pack mega-kegs MegaKegs MegaKegs
pack big-farm-join BigFarmJoin BigFarmJoin
pack smooth-tractor SmoothTractor SmoothTractor
