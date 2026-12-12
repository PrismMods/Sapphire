#!/bin/bash
# Build a shareable zip for testers (drop into UMMMods/ or install via UnityModManager).
#
# Usage:
#   ./release.sh              dev build: Sapphire-<version>-dev-<githash>.zip, no version bump
#   ./release.sh <version>    bump Info.json + VERSION.txt, build Sapphire-<version>.zip
#   ./release.sh modlist [version]   list the published release on modlist.org
#
# The repo is private, so there's no updater pipeline — send the zip directly.

set -e

# modlist.org stores a link to the GitHub zip, so listing a version is a step of its own, run once
# the release is up. Its changelog is the GitHub release's notes.
if [ "$1" = modlist ]; then
    VERSION="${2:-$(cat VERSION.txt)}"
    URL="https://github.com/PrismMods/Sapphire/releases/download/v$VERSION/Sapphire-$VERSION.zip"
    command -v modlist > /dev/null || { echo "The modlist command is missing: cargo install modlist, then modlist auth login." >&2; exit 1; }
    case "$VERSION" in
        *-a*) BRANCH=alpha ;;
        *-b*) BRANCH=beta ;;
        *) BRANCH=main ;;
    esac
    curl -fsLI -o /dev/null "$URL" || { echo "$URL does not download yet: publish the GitHub release first." >&2; exit 1; }
    NOTES=$(gh release view "v$VERSION" -R PrismMods/Sapphire --json body -q .body)
    modlist version create "sapphire@$VERSION" --branch "$BRANCH" --game-version "3.3.0+" \
        --file "umm=$URL" --changelog-file - <<< "$NOTES"
    exit
fi

# The PrismLib bootstrap sources Sapphire/Util vendors must match PrismLib's (PRISMLIB_ROOT, default
# ../PrismLib-suite beside this repo; skipped when that checkout is absent).
PRISMLIB_ROOT="${PRISMLIB_ROOT:-$(dirname "$0")/../PrismLib-suite}"
if [ -x "$PRISMLIB_ROOT/tools/check-vendored.sh" ]; then
    "$PRISMLIB_ROOT/tools/check-vendored.sh" "$(dirname "$0")"/Sapphire/Util/{PrismBootstrap,PrismGate,PrismSettingRows}.cs \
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
    echo "         gh release create v$VERSION $ZIP_NAME --prerelease --title 'Sapphire $VERSION'"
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
if ! xbuild /p:Configuration=Release ${ADOFAI_ROOT:+"/p:AdofaiRoot=$ADOFAI_ROOT"} Sapphire.sln > "$BUILD_LOG" 2>&1; then
    grep -E "error" "$BUILD_LOG" | sort -u >&2
    echo "BUILD FAILED (full log: $BUILD_LOG)" >&2
    exit 1
fi

# Stage the UMM payload (single Sapphire/ folder at the zip root).
STAGE=$(mktemp -d)
trap 'rm -rf "$STAGE"' EXIT
mkdir -p "$STAGE/Sapphire/Resources"
cp Sapphire/bin/Release/Sapphire.dll "$STAGE/Sapphire/"
# Ships with the mod: PrismLib.UI is an ordinary dependency (the UI half needs no shared
# instance). Leaving it out makes the released build fail to load its update toast.
cp lib/PrismLib.UI.dll lib/Facet.0.2.dll "$STAGE/Sapphire/"
# The shared half, under a name no loader picks up as a DLL. PrismBootstrap installs it when it is
# newer than the shared copy, so a first launch needs no network.
cp lib/PrismLib.dll "$STAGE/Sapphire/PrismLib.bundle"
cp Info.json "$STAGE/Sapphire/"
cp Sapphire/Resources/*.ttf "$STAGE/Sapphire/Resources/"
cp Sapphire/Resources/*.txt "$STAGE/Sapphire/Resources/"

rm -f "$ZIP_NAME"
(cd "$STAGE" && zip -qr out.zip Sapphire)
mv "$STAGE/out.zip" "$ZIP_NAME"

echo "Built $ZIP_NAME"
