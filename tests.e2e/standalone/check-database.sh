#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

python3 - "$work" <<'PY'
from pathlib import Path
import hashlib
import sys

folder = Path(sys.argv[1])
image = bytearray(16 + 131072)
image[:5] = b"NES\x1a\x08"
image[16:23] = bytes.fromhex("A9 42 85 02 4C 04 80")
image[-3] = 0x80
digest = hashlib.sha1(image[16:]).hexdigest().upper()
(folder / "original.nes").write_bytes(image)
(folder / "database.xml").write_text(f"""<nes20db>
  <game>
    <prgrom size="131072" sha1="{digest}"/>
    <chrram size="8192"/>
    <rom size="131072" sha1="{digest}"/>
    <pcb mapper="71" submapper="0" mirroring="V" battery="0"/>
    <console type="0" region="0"/>
  </game>
</nes20db>""")
PY

dotnet run -c Release --project "$root/src/NesRecompiler.Cli" -- "$work/original.nes" "$work/game" --full --database "$work/database.xml"
rm "$work/database.xml"
cd "$work/game"
dotnet build Game.csproj -c Release -warnaserror
run=(dotnet bin/Release/net10.0/Game.dll)
"${run[@]}" ../original.nes | grep -F 'RAM[2]=42'
"${run[@]}" ../original.nes --pack-cartridge ../copy.nes
cmp ../original.nes ../copy.nes
