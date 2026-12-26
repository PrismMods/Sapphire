#!/bin/bash
# Build the shareable zips: Sapphire-*.zip for UnityModManager (drop into UMMMods/ or install through it)
# and ML-Sapphire-*.zip for MelonLoader (unpack into the game folder).
#
# Usage:
#   ./release.sh              dev build: both zips named <version>-dev-<githash>, no version bump
#   ./release.sh <version>    bump Info.json, VERSION.txt and LoaderMl.cs, build both zips
#   ./release.sh modlist [version]   list the published release on modlist.org
#
# The repo is private, so there's no updater pipeline — send the zip directly.

set -e
source "$(dirname "$0")/tools/payload.sh"

# modlist.org stores a link to the GitHub zip, so listing a version is a step of its own, run once
# the release is up. Its changelog is the GitHub release's notes.
if [ "$1" = modlist ]; then
    VERSION="${2:-$(cat VERSION.txt)}"
    URL="https://github.com/PrismMods/Sapphire/releases/download/v$VERSION/Sapphire-$VERSION.zip"
    ML_URL="${URL%/*}/ML-${URL##*/}"
    command -v modlist > /dev/null || { echo "The modlist command is missing: cargo install modlist, then modlist auth login." >&2; exit 1; }
    case "$VERSION" in
        *-a*) BRANCH=alpha ;;
        *-b*) BRANCH=beta ;;
        *) BRANCH=main ;;
    esac
    downloads() { curl -fsLI -o /dev/null "$1"; }
    downloads "$URL" || { echo "$URL does not download yet: publish the GitHub release first." >&2; exit 1; }
    FILES=(--file "umm=$URL")
    if downloads "$ML_URL"; then FILES+=(--file "melonloader=$ML_URL"); else echo "v$VERSION has no MelonLoader zip: listing the UMM one alone." >&2; fi
    NOTES=$(gh release view "v$VERSION" -R PrismMods/Sapphire --json body -q .body)
    modlist version create "sapphire@$VERSION" --branch "$BRANCH" --game-version "3.3.0+" \
        "${FILES[@]}" --changelog-file - <<< "$NOTES"
    exit
fi

# The PrismLib bootstrap sources Sapphire/Util vendors must match PrismLib's (PRISMLIB_ROOT, default
# ../PrismLib beside this repo; skipped when that checkout is absent).
PRISMLIB_ROOT="${PRISMLIB_ROOT:-$(dirname "$0")/../PrismLib}"
if [ -x "$PRISMLIB_ROOT/tools/check-vendored.sh" ]; then
    "$PRISMLIB_ROOT/tools/check-vendored.sh" "$(dirname "$0")"/Sapphire/Util/{PrismBootstrap,PrismGate,PrismSettingRows,PrismShortcut,PrismModHost}.cs \
        || { echo "FAIL: copy $PRISMLIB_ROOT/bootstrap/ over the STALE Sapphire/Util files" >&2; exit 1; }
fi

if [ -n "$1" ]; then
    VERSION="$1"
    # A release ships, and builds against, the latest PUBLISHED PrismLib — not whatever dev.sh
    # left in lib/. Needing an unreleased PrismLib API fails here, before anything is bumped:
    # release PrismLib first. Tester zips keep lib/ as it is.
    lib/update-prismlib.sh
    # Checked before anything is bumped: the zip ships Facet beside PrismLib.UI, and the feed may not carry it yet.
    [ -f lib/Facet.0.2.dll ] || { echo "lib/Facet.0.2.dll is missing: the PrismLib feed has no Facet yet (on a dev machine PrismLib's ./dev.sh puts one here). Nothing was bumped." >&2; exit 1; }
    echo "$VERSION" > VERSION.txt
    jq --arg v "$VERSION" '.Version = $v' Info.json > Info.json.tmp && mv Info.json.tmp Info.json
    sed -i.bak -E "s/(MelonInfo\(typeof\(Sapphire\.LoaderMl\), \"Sapphire\", )\"[^\"]*\"/\1\"$VERSION\"/" Sapphire/LoaderMl.cs && rm Sapphire/LoaderMl.cs.bak
    ZIP_NAME="Sapphire-$VERSION.zip"
    # Keep the UMM auto-update feed in sync. DownloadUrl assumes the release is published as
    # tag v<version> with the zip attached (see the publish steps below). raw.githubusercontent
    # serves repository.json publicly; UMM polls it and compares Version.
    URL="https://github.com/PrismMods/Sapphire/releases/download/v$VERSION/$ZIP_NAME"
    jq --arg v "$VERSION" --arg u "$URL" \
        '.Releases[0].Version = $v | .Releases[0].DownloadUrl = $u' repository.json > repository.json.tmp \
        && mv repository.json.tmp repository.json
    echo "Updated repository.json -> $VERSION ($URL)"
    echo "Publish: git add -A && git commit && git push; git tag v$VERSION && git push origin v$VERSION;"
    echo "         gh release create v$VERSION $ZIP_NAME ML-$ZIP_NAME --prerelease --title 'Sapphire $VERSION'"
    echo "         ./release.sh modlist $VERSION"
else
    VERSION=$(cat VERSION.txt)
    HASH=$(git rev-parse --short HEAD 2>/dev/null || echo nogit)
    ZIP_NAME="Sapphire-$VERSION-dev-$HASH.zip"
fi

# Release config: Debug sets <Optimize>false</Optimize> and no source is gated on DEBUG.
# ADOFAI_ROOT, if set, overrides Sapphire.csproj's own per-OS Steam-path autodetection. Passed only
# when set: an empty /p:AdofaiRoot= is still a global property, which the csproj cannot override, so
# its autodetect never ran and no game reference resolved (TMPro, scnEditor "not found").
BUILD_LOG="${TMPDIR:-/tmp}/sapphire-build.log"
for T in ML UMM; do
    if ! dotnet build -c Release -p:LoaderTarget=$T ${ADOFAI_ROOT:+"/p:AdofaiRoot=$ADOFAI_ROOT"} Sapphire.sln > "$BUILD_LOG" 2>&1; then
        grep -E "error" "$BUILD_LOG" | sort -u >&2
        echo "$T BUILD FAILED (full log: $BUILD_LOG)" >&2
        exit 1
    fi
done

# A zip with the wrong DLL in it would not load at all, and the updater goes by MelonInfo's version.
# A 10-character version is stored behind a length byte that is a newline, which grep would stop at.
has() { LC_ALL=C tr '\n' '.' < "$1" | LC_ALL=C grep -aqE "$2"; }
UMM_DLL=Sapphire/bin/Release/Sapphire.dll ML_DLL=Sapphire/bin/ml/Release/Sapphire.dll
has $UMM_DLL UnityModManager && ! has $UMM_DLL MelonLoader || { echo "FAIL: $UMM_DLL is not the UMM build" >&2; exit 1; }
has $ML_DLL MelonLoader && ! has $ML_DLL UnityModManager || { echo "FAIL: $ML_DLL is not the MelonLoader build" >&2; exit 1; }
has $ML_DLL "Sapphire.${VERSION//./\\.}.PrismMods" || { echo "FAIL: LoaderMl.cs's MelonInfo does not say $VERSION" >&2; exit 1; }

STAGE=$(mktemp -d)
trap 'rm -rf "$STAGE"' EXIT
mkdir "$STAGE/umm" "$STAGE/ml"
stage_umm "$STAGE/umm"
stage_ml "$STAGE/ml"
rm -f "$ZIP_NAME" "ML-$ZIP_NAME"
(cd "$STAGE/umm" && zip -qr ../umm.zip Sapphire)
(cd "$STAGE/ml" && zip -qr ../ml.zip Mods)
mv "$STAGE/umm.zip" "$ZIP_NAME"
mv "$STAGE/ml.zip" "ML-$ZIP_NAME"

echo "Built $ZIP_NAME and ML-$ZIP_NAME"
