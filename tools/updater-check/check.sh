#!/bin/bash
# The updater against made-up releases and zips, outside the game (see UpdaterTest.cs). Needs mono and the game's Newtonsoft.Json.
set -e
cd "$(dirname "$0")/../.."
G="${ADOFAI_ROOT:-$HOME/Library/Application Support/Steam/steamapps/common/A Dance of Fire and Ice}"
MAN="$G/ADanceOfFireAndIce.app/Contents/Resources/Data/Managed"; [ -d "$MAN" ] || MAN="$G/ADanceOfFireAndIce_Data/Managed"
W=$(mktemp -d); trap 'rm -rf "$W"' EXIT
cp "$MAN/Newtonsoft.Json.dll" "$W/"
mcs -nologo -langversion:latest -nowarn:0649 -r:"$W/Newtonsoft.Json.dll" -r:Facades/netstandard.dll -r:System.Xml.dll -r:System.IO.Compression.dll -r:System.IO.Compression.FileSystem.dll -out:"$W/t.exe" \
    tools/updater-check/UpdaterTest.cs Sapphire/Util/{UpdateService,SemVer,PrismModHost,PrismBootstrap}.cs
mono "$W/t.exe"
