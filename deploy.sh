#!/bin/bash
# Build and install into the game: deploy.sh [UMM|ML]
# Default: ML on a MelonLoader install that has no UMM Sapphire, else UMM.
set -e
source "$(dirname "$0")/tools/payload.sh"

# The PrismLib bootstrap sources Sapphire/Util vendors must match PrismLib's (PRISMLIB_ROOT, default
# ../PrismLib beside this repo; skipped when that checkout is absent).
PRISMLIB_ROOT="${PRISMLIB_ROOT:-$(dirname "$0")/../PrismLib}"
if [ -x "$PRISMLIB_ROOT/tools/check-vendored.sh" ]; then
    "$PRISMLIB_ROOT/tools/check-vendored.sh" "$(dirname "$0")"/Sapphire/Util/{PrismBootstrap,PrismGate,PrismSettingRows,PrismShortcut,PrismModHost}.cs \
        || { echo "FAIL: copy $PRISMLIB_ROOT/bootstrap/ over the STALE Sapphire/Util files" >&2; exit 1; }
fi

# Steam's install root differs per OS (and Linux has two in the wild — the real data dir and
# the legacy ~/.steam symlink to it); try each candidate and keep whichever actually exists.
# Must match Sapphire.csproj's AdofaiRoot search so build references and deploy target agree.
if [ -n "$ADOFAI_ROOT" ]; then
    GAME_DIR="$ADOFAI_ROOT"
else
    for candidate in \
        "$HOME/.local/share/Steam/steamapps/common/A Dance of Fire and Ice" \
        "$HOME/.steam/steam/steamapps/common/A Dance of Fire and Ice" \
        "$HOME/Library/Application Support/Steam/steamapps/common/A Dance of Fire and Ice"; do
        if [ -d "$candidate" ]; then
            GAME_DIR="$candidate"
            break
        fi
    done
    GAME_DIR="${GAME_DIR:-$HOME/Library/Application Support/Steam/steamapps/common/A Dance of Fire and Ice}"
fi

# Compile-time reference only — the copy the game runs is installed by PrismBootstrap. Fetched
# rather than committed so the checked-in tree never disagrees with the published release.
[ -f "$(dirname "$0")/lib/PrismLib.dll" ] || "$(dirname "$0")/lib/update-prismlib.sh"
[ -f "$(dirname "$0")/lib/PrismLib.UI.dll" ] && [ -f "$(dirname "$0")/lib/Facet.0.2.dll" ] || "$(dirname "$0")/lib/update-prismlib.sh"
[ -f "$(dirname "$0")/lib/Facet.0.2.dll" ] || { echo "lib/Facet.0.2.dll is missing. On a dev machine PrismLib's ./dev.sh puts it here (its tools/update-facet.sh refreshes only PrismLib's lib/); otherwise it comes with the next PrismLib release, through lib/update-prismlib.sh." >&2; exit 1; }

LOADER="$1"
if [ -z "$LOADER" ]; then
    LOADER=UMM
    [ -f "$GAME_DIR/MelonLoader/net35/MelonLoader.dll" ] && [ ! -f "$GAME_DIR/UMMMods/Sapphire/Info.json" ] && LOADER=ML
fi
case "$LOADER" in UMM|ML) ;; *) echo "Usage: deploy.sh [UMM|ML]" >&2; exit 1 ;; esac

# Two loader layouts in the wild: MelonLoader + UMMCompat reads UMMMods/, native UMM reads
# Mods/. Existence alone does not disambiguate — some installs carry a stale, empty UMMMods/
# alongside the Mods/ folder UMM is actually configured to read, so prefer whichever one
# actually HAS mods in it (a folder with an Info.json: a leftover temp/ is not one) over whichever merely exists.
UMM_N=0; [ -d "$GAME_DIR/UMMMods" ] && UMM_N=$(find "$GAME_DIR/UMMMods" -mindepth 2 -maxdepth 2 -name Info.json | wc -l)
MODS_N=0; [ -d "$GAME_DIR/Mods" ]    && MODS_N=$(find "$GAME_DIR/Mods"    -mindepth 2 -maxdepth 2 -name Info.json | wc -l)
if [ "$UMM_N" -gt 0 ]; then
    MODS_DIR="$GAME_DIR/UMMMods"
elif [ "$MODS_N" -gt 0 ]; then
    MODS_DIR="$GAME_DIR/Mods"
elif [ -d "$GAME_DIR/UMMMods" ]; then
    MODS_DIR="$GAME_DIR/UMMMods"
elif [ -d "$GAME_DIR/Mods" ]; then
    MODS_DIR="$GAME_DIR/Mods"
else
    echo "ERROR: no UMMMods/ or Mods/ under $GAME_DIR (set ADOFAI_ROOT?)" >&2
    exit 1
fi

# Release: the Debug config sets <Optimize>false</Optimize>, and nothing in the source is
# gated on the DEBUG symbol, so shipping Debug bought us nothing but slower IL.
# Quiet on success, but a failed build must say why — with set -e and the output discarded,
# a compile error used to end the script with no message at all.
BUILD_LOG="${TMPDIR:-/tmp}/sapphire-build.log"
if ! dotnet build -c Release -p:LoaderTarget=$LOADER "/p:AdofaiRoot=$GAME_DIR" Sapphire.sln > "$BUILD_LOG" 2>&1; then
    grep -E "error" "$BUILD_LOG" | sort -u >&2
    echo "BUILD FAILED (full log: $BUILD_LOG)" >&2
    exit 1
fi

if [ "$LOADER" = ML ]; then
    stage_ml "$GAME_DIR"
    OUT=Sapphire/bin/ml/Release/Sapphire.dll DEST="$GAME_DIR/Mods/Sapphire.dll"
else
    stage_umm "$MODS_DIR"
    OUT=Sapphire/bin/Release/Sapphire.dll DEST="$MODS_DIR/Sapphire/Sapphire.dll"
    # The font bundle was replaced by loose TTFs (Sept 2026); clear one left by an older deploy.
    rm -f "$MODS_DIR/Sapphire/Resources/topaz-fonts"
fi

cmp -s "$OUT" "$DEST" || { echo "ERROR: deployed dll does not match build output" >&2; exit 1; }

echo "Deployed the $LOADER build, $(grep -o '"Version": "[^"]*"' Info.json), to $DEST"
