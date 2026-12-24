# Sourced by deploy.sh and release.sh, run from the repo root: the files each build ships.

# PrismLib.UI is an ordinary dependency: without it the mod fails to load its update toast.
# PrismLib.bundle is the shared half, under a name no loader picks up as a DLL. PrismBootstrap installs
# it when it is newer than the shared copy, so a first launch needs no network.
stage_files() {
    mkdir -p "$1/Resources"
    cp lib/PrismLib.UI.dll lib/Facet.0.2.dll "$1/"
    cp lib/PrismLib.dll "$1/PrismLib.bundle"
    cp Sapphire/Resources/*.ttf Sapphire/Resources/*.txt "$1/Resources/"
}

# stage_umm <mods root>, stage_ml <game folder>
stage_umm() { stage_files "$1/Sapphire"; cp Sapphire/bin/Release/Sapphire.dll Info.json "$1/Sapphire/"; }
# MelonLoader and PrismLib's SyncUi find PrismLib.UI and Facet only in this exact folder, below a
# manifest.json: see Libs in PrismModHost.cs. PrismLib's tools/check-mlzip.sh tests a zip for it.
stage_ml() {
    local files="$1/Mods/SapphireFiles" libs="$1/Mods/SapphireFiles/Runtime/versions/UserLibs"
    stage_files "$files"
    mkdir -p "$libs"
    mv "$files"/*.dll "$libs/"
    echo '{ "name": "Sapphire" }' > "$files/manifest.json"
    cp Sapphire/bin/ml/Release/Sapphire.dll "$1/Mods/"
}
