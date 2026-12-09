#!/usr/bin/env bash
# Builds the loader for the native Linux game (Linux, Steam Deck) and installs it into the game folder,
# optionally with mods built from this repository.
#   Dev/install-linux.sh                          the loader only
#   Dev/install-linux.sh CheatMenu ActionQueue    the loader, then these mods (folder names under Mods/)
#   GAME_DIR=/path/to/Melvor\ Idle\ 2 Dev/install-linux.sh    another Steam library
# Needs the .NET 10 SDK. Installs:
#   <game>/override.cfg                               tells Godot to start MelvorModLoader instead of the game's DLL
#   <game>/data_MelvorModLoader_linuxbsd_x86_64/      the loader and the .NET runtime it starts with
#   <game>/mods/<Mod>/                                each mod named
# Uninstall: delete override.cfg and data_MelvorModLoader_linuxbsd_x86_64.
set -euo pipefail

src="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
game="${GAME_DIR:-}"
if [[ -z "$game" ]]; then
    if [[ -d "$src/../data_GamesByMalcs.Melvor2_linuxbsd_x86_64" ]]; then game="$(cd "$src/.." && pwd)"
    else game="$HOME/.local/share/Steam/steamapps/common/Melvor Idle 2"; fi
fi
gamedata="$game/data_GamesByMalcs.Melvor2_linuxbsd_x86_64"
if [[ ! -f "$gamedata/GamesByMalcs.Melvor2.dll" ]]; then
    echo "The native Linux game was not found in: $game" >&2
    echo "Set GAME_DIR to the folder that holds MelvorIdle2.x86_64." >&2
    exit 1
fi
command -v dotnet >/dev/null || { echo "dotnet was not found: install the .NET 10 SDK first." >&2; exit 1; }
if pgrep -f MelvorIdle2.x86_64 >/dev/null; then echo "Close the game first." >&2; exit 1; fi

build="$(mktemp -d)"
trap 'rm -rf "$build"' EXIT

echo "== Loader -> $game"
dotnet build "$src/Loader" -c Release -r linux-x64 -p:GameDir="$game" -o "$build/loader" -nologo -v quiet
for must in MelvorModLoader.dll MelvorModLoader.runtimeconfig.json MelvorModLoader.deps.json \
            libhostfxr.so libhostpolicy.so libcoreclr.so System.Private.CoreLib.dll; do
    [[ -f "$build/loader/$must" ]] || { echo "The loader build has no $must" >&2; exit 1; }
done
loader="$game/data_MelvorModLoader_linuxbsd_x86_64"
rm -rf "$loader"
mkdir -p "$loader"
# createdump is part of the runtime but not needed (the Windows package leaves out createdump.exe the same way)
find "$build/loader" -maxdepth 1 -type f ! -name createdump ! -name '*.pdb' -exec cp {} "$loader/" \;
printf '[dotnet]\n\nproject/assembly_name="MelvorModLoader"\n' > "$game/override.cfg"
cp "$src/README.txt" "$game/README.txt"
echo "   installed $(ls "$loader" | wc -l) files in data_MelvorModLoader_linuxbsd_x86_64, and override.cfg"

for mod in "$@"; do
    proj="$src/Mods/$mod"
    [[ -f "$proj/$mod.csproj" ]] || { echo "no such mod: $mod" >&2; exit 1; }
    echo "== $mod"
    dotnet build "$proj" -c Release -p:GameDir="$game" -o "$build/$mod" -nologo -v quiet
    dest="$game/mods/$mod"
    mkdir -p "$dest"
    # the DLLs (the mod's own and any library it ships, e.g. Alerts' Tmds.DBus.Protocol.dll), its README and its data
    # folders; a player's own settings in the mods folder are left alone
    cp "$build/$mod/"*.dll "$proj/README.txt" "$dest/"
    for extra in data art lang; do
        [[ -d "$proj/$extra" ]] && cp -r "$proj/$extra" "$dest/"
    done
    echo "   installed mods/$mod"
done
echo "Done. Start the game from Steam; the log is $game/MelvorModLoader.log"
