#!/bin/bash
# Launch, watch and stop a Sons of the Forest TEST instance (Windows, Git Bash).
# Only instances started by this script are touched: they carry the --agent-test tag on their
# command line, and stop/ours look for that tag. A game the user started is never killed.
#
#   sotf-test.sh launch [slot] [extra game args...]   start the game, optionally loading single player save <slot>
#   sotf-test.sh wait [regex] [seconds]               wait for a log line (default: the game scene marker)
#   sotf-test.sh log [lines]                          tail _RedLoader/Latest.log
#   sotf-test.sh errors                               exceptions and errors from this run
#   sotf-test.sh player [lines]                       tail Unity's Player.log
#   sotf-test.sh ours                                 PIDs of tagged test instances
#   sotf-test.sh stop                                 kill tagged test instances only
#   sotf-test.sh shot [out.png]                       capture the game window (needs winshot.ps1 next to this script)
#
# env: GAME   game folder   (default: Steam's default library)
#      STEAM  steam.exe     (default: C:\Program Files (x86)\Steam\steam.exe)
#      RES    window size   (default: 960x540)
GAME="${GAME:-/c/Program Files (x86)/Steam/steamapps/common/Sons Of The Forest}"
STEAM="${STEAM:-/c/Program Files (x86)/Steam/steam.exe}"
RES="${RES:-960x540}"
LOG="$GAME/_RedLoader/Latest.log"
ERR="$GAME/_RedLoader/ErrorLog.log"
PLAYER="$USERPROFILE/AppData/LocalLow/Endnight/SonsOfTheForest/Player.log"
STAMP="${TMPDIR:-/tmp}/sotf-test.start"
TAG="--agent-test"
HERE="$(cd "$(dirname "$0")" && pwd)"

ours() {
    powershell.exe -NoProfile -Command "Get-CimInstance Win32_Process -Filter \"Name='SonsOfTheForest.exe'\" | Where-Object { \$_.CommandLine -like '*$TAG*' } | ForEach-Object { \$_.ProcessId }" | tr -d '\r'
}

any_running() { tasklist //FI "IMAGENAME eq SonsOfTheForest.exe" 2>/dev/null | grep -qi SonsOfTheForest; }

case "$1" in
launch)
    shift
    if any_running; then
        [ -n "$(ours)" ] && echo "a test instance is already running: $(ours | tr '\n' ' ')" || echo "the game is already running and it is not a test instance: leave it alone"
        exit 1
    fi
    slot="$1"; [ -n "$slot" ] && shift
    date +%s > "$STAMP"
    "$STEAM" -applaunch 1326470 -screen-width "${RES%x*}" -screen-height "${RES#*x}" -screen-fullscreen 0 "$TAG" ${slot:+--savegame "$slot"} "$@" &
    echo "launched${slot:+ with save $slot}"
    ;;
wait)
    pat="${2:-=== Game Scene Initialized ===}"; secs="${3:-300}"; t0=$(cat "$STAMP" 2>/dev/null || echo 0)
    for i in $(seq 1 "$secs"); do
        if [ -f "$LOG" ] && [ "$(stat -c %Y "$LOG")" -ge "$t0" ] && grep -aqE "$pat" "$LOG"; then echo "ready after ${i}s"; exit 0; fi
        if [ "$i" -gt 60 ] && [ -z "$(ours)" ]; then echo "the test instance exited, see: $0 errors"; exit 1; fi
        sleep 1
    done
    echo "timeout waiting for '$pat'"; exit 1
    ;;
log) tail -n "${2:-60}" "$LOG" ;;
errors) grep -aiE "exception|error|failed" "$LOG" | tail -n 80; [ -s "$ERR" ] && { echo "== ErrorLog.log"; tail -n 80 "$ERR"; } ;;
player) tail -n "${2:-60}" "$PLAYER" ;;
ours) ours ;;
stop)
    pids=$(ours)
    [ -z "$pids" ] && { echo "no test instance running"; exit 0; }
    for p in $pids; do taskkill //PID "$p" //F >/dev/null && echo "stopped $p"; done
    ;;
shot) powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$(cygpath -w "$HERE/winshot.ps1")" -Out "$(cygpath -w "${2:-${TMPDIR:-/tmp}/sotf-shot.png}")" ;;
*) sed -n 2,17p "$0"; exit 1 ;;
esac
