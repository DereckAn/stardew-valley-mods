#!/bin/bash
# Runs the mod in the real game on a temporary copy of a save. Your saves and Mods folder are only read.
# Usage: test/run.sh <save folder> [test]     (test: only run coop, menu, night, rules, settings or speed; set GAME_PATH if the game isn't in the default macOS Steam folder)
set -euo pipefail
save="${1:?usage: test/run.sh <save folder>}"
save="$(cd "$save" && pwd)"
here="$(cd "$(dirname "$0")/.." && pwd)"
export GamePath="${GAME_PATH:-$HOME/Library/Application Support/Steam/steamapps/common/Stardew Valley/Contents/MacOS}"
tmp="$(mktemp -d)"
echo "logs: $tmp"

dotnet build -v q --nologo "$here/mod" >"$tmp/build.txt" && dotnet build -v q --nologo "$here/test" >>"$tmp/build.txt" || { cat "$tmp/build.txt"; exit 1; }

setup() { # name, Automate's settings (default: as if it was just installed)
    local dir="$tmp/$1"
    mkdir -p "$dir/mods" "$dir/config/StardewValley/Saves" "$dir/data"
    cp -R "$save" "$dir/config/StardewValley/Saves/"
    cp -R "$GamePath/Mods/Automate" "$dir/mods/"
    cp -R "$here/mod/bin" "$dir/mods/AutomateItemFilter"
    cp -R "$here/test/bin" "$dir/mods/TestDriver"
    echo "{ \"AutomationInterval\": 60, \"MachineOverrides\": { ${2:-} } }" >"$dir/mods/Automate/config.json"
}
run() { # name, test mode
    local dir="$tmp/$1" log="$tmp/$1/config/StardewValley/ErrorLogs/SMAPI-latest.txt"
    (cd "$GamePath" && TEST_MODE="$2" COOP_DIR="$tmp/coop" XDG_CONFIG_HOME="$dir/config" XDG_DATA_HOME="$dir/data" exec ./StardewModdingAPI --no-terminal --mods-path "$dir/mods") >"$dir/$2.out" 2>&1 &
    local pid=$!
    for ((i = 0; i < 90; i++)); do kill -0 $pid 2>/dev/null || break; sleep 1; done
    kill $pid 2>/dev/null && echo "TIMEOUT $1/$2"
    cp "$log" "$dir/$2.log"
    grep -q "DONE $2" "$dir/$2.log" || echo "FAIL $1/$2 did not finish"
}

coop() { # the host and a friend, in two games on this computer
    mkdir "$tmp/coop"
    setup host; setup guest; rm -r "$tmp/guest/config/StardewValley/Saves/"*
    run host host & local host=$!
    run guest guest; wait $host
}

if [ "${2:-}" = coop ]; then
    coop
    grep -hE -A3 '(PASS|FAIL|DONE)|ERROR' "$tmp"/{host/host,guest/guest}.log || true
    exit
elif [ -n "${2:-}" ]; then
    setup "$2"; run "$2" "$2"
    grep -hE -A3 '(PASS|FAIL|DONE)|ERROR' "$tmp/$2/$2.log" || true
    exit
fi

# the menu test uses the settings that version 0.1.0 needed
setup rules; setup night; setup speed; setup settings; setup menu '"MiniShippingBin": { "Enabled": false }, "DereckAn.AutomateItemFilter/MiniShippingBin": { "Priority": -5 }'
(run rules rules; run rules reload) & a=$!
(run speed speed; coop) & b=$!
(run settings settings; rm -r "$tmp/settings/mods/AutomateItemFilter"; run settings removed) & c=$!
run menu menu & d=$!
run night night & e=$!
wait $a $b $c $d $e

grep -hoE '(PASS|FAIL|SPEED|DONE).*' "$tmp"/{rules,menu,night,settings,speed,host,guest}/*.log || true
warned() { sed -n "/CHECK $1/,/CHECK/p" "$tmp/settings/settings.log" | sed 1d | grep -q 'it will sell EVERYTHING'; }
warned broken && echo "PASS warns if Automate's own bin is on" || echo "FAIL no warning if Automate's own bin is on"
warned patched && echo "FAIL false warning" || echo "PASS no warning if it's off"
grep -q '"MiniShippingBin"' "$tmp/settings/mods/Automate/config.json" && echo "FAIL Automate's settings file was changed" || echo "PASS Automate's settings file isn't changed"
grep -hE '(ERROR|WARN ) +(Automate|SMAPI)' "$tmp"/{rules,menu,night,speed,host,guest}/*.log | grep -v 'no-terminal' | cut -c1-250 || true
