#!/usr/bin/env bash
# Packs one mod for upload (Linux; the Windows counterpart is package.ps1), from a clean Release build:
#   Dev/package-mod.sh Alerts      ->  dist/Alerts-<version>.zip
# The zip has the game folder's layout (mods/<Mod>/...), so a player extracts it into the game folder. Only what is
# listed here goes in: the build's DLLs (the mod and any library it ships), README.txt, THIRD-PARTY-NOTICES.txt and the
# data folders, all from the SOURCE tree, never from the installed mods folder with a player's own settings.
# The zip is opened again and checked; the script fails when anything differs.
set -euo pipefail
mod="${1:?usage: Dev/package-mod.sh <Mod>}"
src="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
proj="$src/Mods/$mod"
[[ -f "$proj/$mod.csproj" ]] || { echo "no such mod: $mod" >&2; exit 1; }
version="$(sed -n 's|.*<Version>\(.*\)</Version>.*|\1|p' "$proj/$mod.csproj" | head -1)"
[[ -n "$version" ]] || { echo "no <Version> in $mod.csproj" >&2; exit 1; }
head -3 "$proj/README.txt" | grep -qF "$version" || { echo "README.txt does not name version $version in its first lines" >&2; exit 1; }

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
game_arg=()
[[ -n "${GAME_DIR:-}" ]] && game_arg=(-p:GameDir="$GAME_DIR")   # (an empty GameDir would stop Directory.Build.props finding the game)
dotnet build "$proj" -c Release -o "$work/build" -nologo -v quiet "${game_arg[@]}" > "$work/build.log" 2>&1 \
    || { grep -E 'error' "$work/build.log" | head -10; echo "the build of $mod failed" >&2; exit 1; }
warnings=$(grep -c 'warning CS' "$work/build.log" || true)

stage="$work/stage/mods/$mod"
mkdir -p "$stage"
cp "$work/build/"*.dll "$stage/"
cp "$proj/README.txt" "$stage/"
[[ -f "$proj/THIRD-PARTY-NOTICES.txt" ]] && cp "$proj/THIRD-PARTY-NOTICES.txt" "$stage/"
for extra in data art lang; do
    if [[ -d "$proj/$extra" ]]; then cp -r "$proj/$extra" "$stage/"; fi
done
[[ -f "$stage/$mod.dll" ]] || { echo "the build has no $mod.dll" >&2; exit 1; }

mkdir -p "$src/dist"
zip="$src/dist/$mod-$version.zip"
rm -f "$zip"
# forward slashes, sorted, nothing a player must keep for themselves (settings, saves, logs, debug files)
python3 -I - "$work/stage" "$zip" <<'PY'
import os, sys, zipfile
stage, out = sys.argv[1], sys.argv[2]
names = sorted(os.path.relpath(os.path.join(d, f), stage).replace(os.sep, "/") for d, _, fs in os.walk(stage) for f in fs)
banned = [n for n in names if n.endswith((".pdb", ".sav", ".log", ".tmp", ".broken")) or n.split("/")[-1] in ("alerts.json", "settings.json", "hotkeys.json")]
if banned: sys.exit("must never ship: " + ", ".join(banned))
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    for n in names: z.write(os.path.join(stage, n), n)
with zipfile.ZipFile(out) as z:
    got = z.namelist()
if got != names: sys.exit("the zip does not hold what was staged")
for n in got: print("  " + n)
PY
echo "$zip  $(stat -c %s "$zip") bytes  (build warnings: $warnings)"
echo "$mod.dll  version $version  sha256 $(sha256sum "$work/build/$mod.dll" | cut -d' ' -f1)"
