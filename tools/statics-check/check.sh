#!/bin/bash
# Runs a built mod's static initializers against game builds, outside the game (see StaticsCheck.cs).
#   tools/statics-check/check.sh <mod.dll> [gameDir]...     default: the installed game
set -e
HERE=$(cd "$(dirname "$0")" && pwd)
MOD=$1; shift
STEAM="$HOME/Library/Application Support/Steam/steamapps/common/A Dance of Fire and Ice"
[ $# -gt 0 ] || set -- "$STEAM"
EXE="${TMPDIR:-/tmp}/statics-check.exe"
mcs -nologo -out:"$EXE" "$HERE/StaticsCheck.cs"
bad=0
for G in "$@"; do
    M="$G/ADanceOfFireAndIce.app/Contents/Resources/Data/Managed"; [ -d "$M" ] || M="$G/ADanceOfFireAndIce_Data/Managed"
    echo "$G"
    # mono prints a paragraph per engine call it can't make; only the check's own lines matter
    mono "$EXE" "$MOD" "$M" "$(dirname "$MOD")" "$STEAM/celestine" "$HERE/../../lib" 2>&1 | grep -E '^(PASS|FAIL|  [A-Z])' | tee "$EXE.out"
    grep -q '^PASS' "$EXE.out" || bad=1
done
exit $bad
