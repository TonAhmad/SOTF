#!/bin/bash
# Build Live.dll and hand it to the LiveBridge mod in the running game, then print what it logged.
# env: GAME (game folder), PAT (extra log regex), WAIT (seconds, default 60), CUT (line width, default 600)
G="${GAME:-/c/Program Files (x86)/Steam/steamapps/common/Sons Of The Forest}"
L="$G/_RedLoader/Latest.log"
tasklist 2>/dev/null | grep -qi SonsOfTheForest || { echo "the game is not running"; exit 1; }
[ -f "$L" ] || { echo "no log at $L"; exit 1; }
n=$(wc -l < "$L")
cd "$(dirname "$0")" && touch Live.cs
err=$(dotnet build -v q -nologo -p:GameDir="$(cygpath -w "$G" 2>/dev/null || echo "$G")" 2>&1 | grep -E " error " | sort -u)
[ -n "$err" ] && { echo "$err"; exit 1; }
D="$G/Scripts"; mkdir -p "$D"
cp bin/Debug/net6/Live.pdb "$D/Live.pdb"
cp bin/Debug/net6/Live.dll "$D/Live.tmp" && mv -f "$D/Live.tmp" "$D/Live.dll"
for _ in $(seq 1 "${WAIT:-60}"); do tail -n +$((n+1)) "$L" | grep -q "\[live\] done" && break; sleep 1; done
tail -n +$((n+1)) "$L" | grep -a -E "\[live\]|${PAT:-\[live\]}|Exception|rror" | cut -c1-"${CUT:-600}"
