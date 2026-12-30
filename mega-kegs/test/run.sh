#!/bin/bash
# Runs the mod in the real game on temporary copies of a save. Your saves and Mods folder are only read.
# Usage: test/run.sh <save folder> [mods folder] [test]     (mods folder: also load every mod in it, or ""; test: only run hand, automate, night or coop; set GAME_PATH if the game isn't in the default macOS Steam folder)
set -euo pipefail
save="$(cd "${1:?usage: test/run.sh <save folder> [mods folder]}" && pwd)"
others="${2:-}"
tests="${3:-hand automate night coop}"
here="$(cd "$(dirname "$0")/.." && pwd)"
export GamePath="${GAME_PATH:-$HOME/Library/Application Support/Steam/steamapps/common/Stardew Valley/Contents/MacOS}"
tmp="$(mktemp -d)"
echo "logs: $tmp"

dotnet build -v q --nologo "$here/mod" >"$tmp/build.txt" && dotnet build -v q --nologo "$here/test" >>"$tmp/build.txt" || { cat "$tmp/build.txt"; exit 1; }

setup() {
    local dir="$tmp/$1"
    mkdir -p "$dir/mods" "$dir/config/StardewValley/Saves" "$dir/data"
    cp -R "$save" "$dir/config/StardewValley/Saves/"
    if [ -n "$others" ]; then cp -Rc "$others/." "$dir/mods/"; else cp -R "$GamePath/Mods/Automate" "$dir/mods/"; fi
    echo '{ "AutomationInterval": 60 }' >"$dir/mods/Automate/config.json"
    rm -rf "$dir/mods/MegaKegs"
    cp -R "$here/mod/bin" "$dir/mods/MegaKegs"
    cp -R "$here/test/bin" "$dir/mods/TestDriver"
}
run() { # name, test mode, log name
    local dir="$tmp/$1" log="$tmp/$1/config/StardewValley/ErrorLogs/SMAPI-latest.txt" out="$tmp/$1/${3:-$2}.log"
    (cd "$GamePath" && TEST_MODE="$2" COOP_DIR="$tmp/${1##*-}-coop" XDG_CONFIG_HOME="$dir/config" XDG_DATA_HOME="$dir/data" exec ./StardewModdingAPI --no-terminal --mods-path "$dir/mods") >"$out.txt" 2>&1 &
    local pid=$!
    for ((i = 0; i < 90; i++)); do kill -0 $pid 2>/dev/null || break; sleep 1; done
    kill $pid 2>/dev/null && echo "TIMEOUT $1/$2"
    cp "$log" "$out"
    grep -q "DONE $2" "$out" || echo "FAIL $1/$2 did not finish"
}

night() {
    run night night
    run night reload
    mv "$tmp/night/mods/MegaKegs" "$tmp/night/MegaKegs" # play one day without the mod, then put it back
    run night nomod
    mv "$tmp/night/MegaKegs" "$tmp/night/mods/MegaKegs"
    run night reload reinstalled
}

coop() { # the host and a friend, in two games on this computer
    rm -r "$tmp"/{guest-a,guest-b}/config/StardewValley/Saves/*
    rm -r "$tmp/guest-b/mods/MegaKegs" # this friend doesn't have the mod
    mkdir "$tmp/a-coop" "$tmp/b-coop"
    run host-a host & run guest-a guest; wait
    run host-b host-warned & run guest-b guest-without-mod; wait
}

for test in $tests; do
    if [ "$test" = coop ]; then setup host-a; setup guest-a; setup host-b; setup guest-b; else setup "$test"; fi
done
for test in $tests; do
    if [ "$test" = night ]; then night & elif [ "$test" = coop ]; then coop & else run "$test" "$test" & fi
done
wait

for log in "$tmp"/{hand/hand,automate/automate,night/night,night/reload,night/nomod,night/reinstalled,host-a/host,guest-a/guest,host-b/host-warned,guest-b/guest-without-mod}.log; do
    [ -f "$log" ] || continue
    echo "== $(basename "$log" .log)"
    grep -A2 -hoE '(PASS|FAIL|DONE).*|^ +(expected|actual): .*' "$log" | grep -v '^--$' || true
    grep -hE '(ERROR|WARN ) +(Mega Kegs|Automate|SMAPI|game)' "$log" | grep -vE 'no-terminal' | cut -c1-250 | sort | uniq -c || true
done
