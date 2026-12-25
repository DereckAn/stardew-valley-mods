#!/bin/bash
# Runs the mod in the real game on a temporary copy of a save. Your saves and Mods folder are only read.
# Usage: test/run.sh <save folder> [test]     (test: only run menu, night, rules or speed; set GAME_PATH if the game isn't in the default macOS Steam folder)
set -euo pipefail
save="${1:?usage: test/run.sh <save folder>}"
save="$(cd "$save" && pwd)"
here="$(cd "$(dirname "$0")/.." && pwd)"
export GamePath="${GAME_PATH:-$HOME/Library/Application Support/Steam/steamapps/common/Stardew Valley/Contents/MacOS}"
tmp="$(mktemp -d)"
echo "logs: $tmp"

dotnet build -v q --nologo "$here/mod" >"$tmp/build.txt" && dotnet build -v q --nologo "$here/test" >>"$tmp/build.txt" || { cat "$tmp/build.txt"; exit 1; }

setup() { # name, Automate's own bin enabled
    local dir="$tmp/$1"
    mkdir -p "$dir/mods" "$dir/config/StardewValley/Saves" "$dir/data"
    cp -R "$save" "$dir/config/StardewValley/Saves/"
    cp -R "$GamePath/Mods/Automate" "$dir/mods/"
    cp -R "$here/mod/bin" "$dir/mods/AutomateItemFilter"
    cp -R "$here/test/bin" "$dir/mods/TestDriver"
    cat >"$dir/mods/Automate/config.json" <<JSON
{ "AutomationInterval": 60, "MachineOverrides": {
  "MiniShippingBin": { "Enabled": $2 },
  "DereckAn.AutomateItemFilter/MiniShippingBin": { "Priority": -2 } } }
JSON
}
run() { # name, test mode
    local dir="$tmp/$1" log="$tmp/$1/config/StardewValley/ErrorLogs/SMAPI-latest.txt"
    (cd "$GamePath" && TEST_MODE="$2" XDG_CONFIG_HOME="$dir/config" XDG_DATA_HOME="$dir/data" exec ./StardewModdingAPI --no-terminal --mods-path "$dir/mods") >"$dir/$2.out" 2>&1 &
    local pid=$!
    for ((i = 0; i < 90; i++)); do kill -0 $pid 2>/dev/null || break; sleep 1; done
    kill $pid 2>/dev/null && echo "TIMEOUT $1/$2"
    cp "$log" "$dir/$2.log"
    grep -q "DONE $2" "$dir/$2.log" || echo "FAIL $1/$2 did not finish"
}

if [ -n "${2:-}" ]; then
    setup "$2" false; run "$2" "$2"
    grep -hE -A3 '(PASS|FAIL|DONE)|ERROR' "$tmp/$2/$2.log" || true
    exit
fi

setup rules false; setup menu false; setup night false; setup speed false; setup misconfigured true
(run rules rules; run rules reload) & a=$!
run speed speed & b=$!
run misconfigured idle & c=$!
run menu menu & d=$!
run night night & e=$!
wait $a $b $c $d $e

grep -hoE '(PASS|FAIL|SPEED|DONE).*' "$tmp"/{rules,menu,night,speed}/*.log || true
grep -q 'it will sell EVERYTHING' "$tmp/misconfigured/idle.log" && echo "PASS warns if Automate's own bin is on" || echo "FAIL no warning if Automate's own bin is on"
grep -q 'it will sell EVERYTHING' "$tmp/rules/rules.log" && echo "FAIL false warning" || echo "PASS no warning if set up right"
grep -hE '(ERROR|WARN ) +(Automate|SMAPI)' "$tmp"/{rules,menu,night,speed}/*.log | grep -v 'no-terminal' | cut -c1-250 || true
