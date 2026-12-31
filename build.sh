#!/usr/bin/env bash
# Build DorfromantikHint.cs with the .NET Framework C# 5 compiler and install it into BepInEx/plugins.
# NOTE: csc.exe chokes on forward-slash absolute paths (it strips the dir before the file name) —
# pass native backslash Windows paths to it.
set -euo pipefail

PROJ='C:\Users\sanya\dev\dorfromantik-hint'
GAME='C:\Program Files (x86)\Steam\steamapps\common\Dorfromantik'
CSC="/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
OUT_DIR="$PROJ\\bin"

mkdir -p "$PROJ/src" "$(cygpath -u "$OUT_DIR")"
REFS=(
  "/r:C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\System.dll"
  "/r:C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\System.Core.dll"
  "/r:$GAME\\BepInEx\\core\\BepInEx.dll"
  "/r:$GAME\\Dorfromantik_Data\\Managed\\Assembly-CSharp.dll"
  "/r:$GAME\\Dorfromantik_Data\\Managed\\Unity.InputSystem.dll"
)
for f in "/c/Program Files (x86)/Steam/steamapps/common/Dorfromantik/Dorfromantik_Data/Managed"/UnityEngine*.dll; do
  REFS+=("/r:$GAME\\Dorfromantik_Data\\Managed\\$(basename "$f")")
done
"$CSC" /noconfig /nologo /target:library /optimize+ /warn:0 \
  "${REFS[@]}" \
  "/out:$OUT_DIR\\DorfromantikHint.dll" \
  "$PROJ\\src\\DorfromantikHint.cs"

PLUGINS="/c/Program Files (x86)/Steam/steamapps/common/Dorfromantik/BepInEx/plugins/DorfromantikHint"
mkdir -p "$PLUGINS"
cp "$(cygpath -u "$OUT_DIR")/DorfromantikHint.dll" "$PLUGINS/DorfromantikHint.dll"
echo "built and installed: $PLUGINS/DorfromantikHint.dll"
