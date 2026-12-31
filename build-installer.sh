#!/usr/bin/env bash
# Build a single-file Windows installer for the plugin:
#   bin/DorfromantikHintSetup.exe  (plugin DLL + BepInEx bundle embedded)
# Run the exe from any directory (double-click): it locates Dorfromantik and installs
# into BepInEx/plugins. No extra bundle files are left in the project.
set -euo pipefail

PROJ_U="$(cd "$(dirname "$0")" && pwd -W)"
PROJ="$(cygpath -w "$PROJ_U")"
GAME_U="${DORFROMANTIK_DIR:-/c/Program Files (x86)/Steam/steamapps/common/Dorfromantik}"
CSC="/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
FW='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'

# 1) build the plugin DLL (and install it into the local game, as before)
bash "$PROJ_U/build.sh"

# 2) pack the pinned BepInEx bundle into a temporary zip (deleted after embedding)
TMPDIR_U="${TMPDIR:-/tmp}"
BUNDLE_U="$(mktemp "$TMPDIR_U/dorfromantik_hint_bundle_XXXXXX.zip")"
trap 'rm -f "$BUNDLE_U"' EXIT
python3 "$PROJ_U/src/make_bundle.py" "$(cygpath -w "$GAME_U")" "$(cygpath -w "$BUNDLE_U")"

# 3) compile the installer exe with both files embedded as resources
"$CSC" /noconfig /nologo /target:winexe /optimize+ /warn:0 \
  "/r:$FW\\System.dll" \
  "/r:$FW\\System.Core.dll" \
  "/r:$FW\\System.Windows.Forms.dll" \
  "/r:$FW\\System.IO.Compression.dll" \
  "/r:$FW\\System.IO.Compression.FileSystem.dll" \
  "/resource:$(cygpath -w "$BUNDLE_U"),bepinex_bundle.zip" \
  "/resource:$PROJ\\bin\\DorfromantikHint.dll,PluginDll" \
  "/out:$PROJ\\bin\\DorfromantikHintSetup.exe" \
  "$PROJ\\src\\Installer.cs"

echo "installer built: $PROJ\\bin\\DorfromantikHintSetup.exe"
