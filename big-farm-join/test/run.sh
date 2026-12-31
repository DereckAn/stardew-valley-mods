#!/bin/bash
# Joins two real games on this computer through Steam's library, on temporary copies of a save. Your saves and Mods folder are only read. Steam must be running.
# Usage: test/run.sh <save folder> [mods folder] [test]
#   A small save is best: the test makes its farm big. With a mods folder it also loads those mods, and joins the farm as it is.
#   test: only run both, neither, warn or small. Use "" to skip the mods folder.
#   Set GAME_PATH if the game isn't in the default macOS Steam folder.
set -euo pipefail
save="$(cd "${1:?usage: test/run.sh <save folder> [mods folder]}" && pwd)"
others="${2:-}"
here="$(cd "$(dirname "$0")/.." && pwd)"
export GamePath="${GAME_PATH:-$HOME/Library/Application Support/Steam/steamapps/common/Stardew Valley/Contents/MacOS}"
tmp="$(mktemp -d)"
echo "logs: $tmp"

dotnet build -v q --nologo "$here/mod" >"$tmp/build.txt" && dotnet build -v q --nologo "$here/test" >>"$tmp/build.txt" || { cat "$tmp/build.txt"; exit 1; }

start() { # test, role, port, whether it has the mod
    local dir="$tmp/$1/$2"
    mkdir -p "$dir/mods" "$dir/config/StardewValley/Saves" "$dir/data" "$tmp/$1/flags"
    [ "$2" = guest ] || cp -Rc "$save" "$dir/config/StardewValley/Saves/"
    [ -z "$others" ] || cp -Rc "$others/." "$dir/mods/"
    rm -rf "$dir/mods/BigFarmJoin" "$dir/mods/SaveBackup" # the backups go in the real game folder
    [ "$4" = no ] || cp -R "$here/mod/bin" "$dir/mods/BigFarmJoin"
    cp -R "$here/test/bin" "$dir/mods/TestDriver"
    cd "$GamePath"
    TEST_NAME="$1" TEST_ROLE="$2" TEST_PORT="$3" TEST_DIR="$tmp/$1/flags" TEST_KEEP_FARM="${others:+1}" XDG_CONFIG_HOME="$dir/config" XDG_DATA_HOME="$dir/data" \
        ./StardewModdingAPI --no-terminal --mods-path "$dir/mods" >"$dir/out.txt" 2>&1 &
    local pid=$!
    for ((i = 0; i < ${others:+2}90; i++)); do kill -0 $pid 2>/dev/null || break; sleep 1; done
    kill $pid 2>/dev/null && echo "TIMEOUT $1/$2" || true
}
pair() { start "$1" host "$2" "$3" & start "$1" guest "$2" "$4" & wait; }

tests="${3:-both neither warn small}"
[ -z "$others" ] || tests="both"
port=47811
for test in $tests; do
    case $test in both) has="yes yes" ;; neither) has="no no" ;; *) has="yes no" ;; esac
    pair "$test" $port $has &
    port=$((port + 1)) # not in the line above, which runs in its own process
done
wait

for test in $tests; do
    for role in host guest; do
        log="$tmp/$test/$role/config/StardewValley/ErrorLogs/SMAPI-latest.txt"
        echo "== $test: $role"
        grep -A2 -hoE '(PASS|FAIL|DONE|status:|joined in).*|^ +(expected|actual): .*' "$log" | grep -vE '^(--$|\[)' || true
        grep -q "$role: DONE" "$log" || echo "FAIL $test/$role did not finish"
        case "$test $role" in
            "neither host" | "warn host") grep -q 'Failed to send message (k_EResultInvalidParam)' "$log" || echo "FAIL $test: Steam didn't refuse the farm, so this test proves nothing" ;;
        esac
        grep -hE 'Failed to send|pieces|(ERROR|WARN ) +(Big Farm Join|SMAPI|game)' "$log" | grep -vE 'no-terminal|encrypted app ticket' | cut -c1-220 | sort | uniq -c || true
    done
done
