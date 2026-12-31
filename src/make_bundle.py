#!/usr/bin/env python3
"""Pack the known-good BepInEx 5 Mono bundle for Dorfromantik into a zip
(BepInEx core + config, Doorstop, winhttp, unstripped_corlib)."""
import os
import sys
import zipfile

GAME = sys.argv[1] if len(sys.argv) > 1 else r"C:\Program Files (x86)\Steam\steamapps\common\Dorfromantik"
OUT = sys.argv[2] if len(sys.argv) > 2 else os.path.join(os.path.dirname(__file__), "bepinex_bundle.zip")

items = []
for rel in ("BepInEx/core", "BepInEx/config", "unstripped_corlib"):
    base = os.path.join(GAME, rel)
    for root, dirs, files in os.walk(base):
        for f in files:
            p = os.path.join(root, f)
            arc = os.path.relpath(p, GAME)
            # do not ship the plugin's own config (user settings) or BepInEx logs
            if rel == "BepInEx/config" and not f.lower() == "bepinex.cfg":
                continue
            items.append((p, arc))
for rel in ("doorstop_config.ini", "winhttp.dll"):
    p = os.path.join(GAME, rel)
    if os.path.isfile(p):
        items.append((p, rel))

if not items:
    raise SystemExit("game/BepInEx files not found: " + GAME)

with zipfile.ZipFile(OUT, "w", zipfile.ZIP_DEFLATED) as z:
    for p, arc in items:
        z.write(p, arc)
print("bundle: %d files -> %s (%d bytes)" % (len(items), OUT, os.path.getsize(OUT)))
