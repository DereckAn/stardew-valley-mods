#!/bin/bash
# Works the land with a real tractor in two connected games on this computer, on temporary copies of a save. Your saves and Mods folder are only read. Steam must be running.
# Usage: test/run.sh <save folder> [test...]
#   Tests: before (without this mod, to compare), host (the host drives), guest (the friend drives), alone, allmods (with every mod in your Mods folder).
#   Set GAME_PATH if the game isn't in the default macOS Steam folder, and JOBS to only run some jobs.
set -euo pipefail
save="$(cd "${1:?usage: test/run.sh <save folder> [test...]}" && pwd)"
shift
tests="${*:-before host guest alone}"
here="$(cd "$(dirname "$0")/.." && pwd)"
export GamePath="${GAME_PATH:-$HOME/Library/Application Support/Steam/steamapps/common/Stardew Valley/Contents/MacOS}"
jobs="${JOBS:-water harvest fullbag stones trees weeds}"
tmp="$(mktemp -d)"
echo "logs: $tmp"

dotnet build -v q --nologo "$here/mod" >"$tmp/build.txt" && dotnet build -v q --nologo "$here/test" >>"$tmp/build.txt" || { cat "$tmp/build.txt"; exit 1; }

start() { # test, role, port
    local dir="$tmp/$1/$2" driver=host seconds=170
    mkdir -p "$dir/mods" "$dir/config/StardewValley/Saves" "$dir/data" "$tmp/$1/flags"
    [ "$2" = guest ] || cp -Rc "$save" "$dir/config/StardewValley/Saves/"
    if [ "$1" = allmods ]; then cp -Rc "$GamePath/Mods/." "$dir/mods/"; seconds=400; else cp -Rc "$GamePath/Mods/TractorMod" "$dir/mods/"; fi
    rm -rf "$dir/mods/SmoothTractor" "$dir/mods/SaveBackup" # the backups go in the real game folder
    [ "$1" = before ] || cp -R "$here/mod/bin" "$dir/mods/SmoothTractor"
    cp -R "$here/test/bin" "$dir/mods/TestDriver"
    [ "$1" != guest ] || driver=guest
    cd "$GamePath"
    TEST_ROLE="$2" TEST_DRIVER="$driver" TEST_JOBS="$jobs" TEST_PORT="$3" TEST_DIR="$tmp/$1/flags" TEST_SOLO="$([ "$1" = alone ] && echo 1)" TEST_KEEP_FARM="$([ "$1" = allmods ] && echo 1)" \
        XDG_CONFIG_HOME="$dir/config" XDG_DATA_HOME="$dir/data" ./StardewModdingAPI --no-terminal --mods-path "$dir/mods" >"$dir/out.txt" 2>&1 &
    local pid=$!
    for ((i = 0; i < seconds; i++)); do kill -0 $pid 2>/dev/null || break; sleep 1; done
    kill $pid 2>/dev/null && echo "TIMEOUT $1/$2" || true
}

port=47841
for test in $tests; do
    start "$test" host $port &
    [ "$test" = alone ] || start "$test" guest $port &
    port=$((port + 1))
done
wait

for test in $tests; do
    for role in host guest; do
        log="$tmp/$test/$role/config/StardewValley/ErrorLogs/SMAPI-latest.txt"
        [ -f "$log" ] || continue
        echo "== $test: $role"
        grep -A2 -hoE '(PASS|FAIL|DONE|RESULT|COUNT).*|^ +(expected|actual): .*' "$log" | grep -vE '^(--$|\[)' || true
        if [ -d "$tmp/before" ] && [ "$test" != before ] && grep -q COUNT "$log"; then # the same work must give the same result
            diff <(grep -ho 'COUNT.*' "$tmp"/before/*/config/StardewValley/ErrorLogs/SMAPI-latest.txt) <(grep -o 'COUNT.*' "$log") && echo "PASS same tiles, items and XP as without the mod" || echo "FAIL $test: not the same as without the mod"
        fi
        grep -q "$role: DONE" "$log" || echo "FAIL $test/$role did not finish"
        grep -hE 'Failed to send|net field parent|(ERROR|WARN ) +(Smooth Tractor|Tractor Mod|SMAPI|game)' "$log" | grep -vE 'no-terminal|encrypted app ticket' | cut -c15-220 | sort | uniq -c | head -8 || true
    done
done
