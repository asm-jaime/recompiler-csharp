#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

multi_region_collection_should_start_each_game_at_ntsc_rate() {
    python3 - "$work" <<'PY'
from pathlib import Path
from struct import pack_into
import hashlib
import sys

folder = Path(sys.argv[1])
image = bytearray(16 + 2 * 262144)
image[:8] = b"NES\x1a\x20\x00\x81\x60"
for index in range(2):
    start = 16 + (index + 1) * 262144 - 16384
    entry = 0xC010 + index * 16
    pack_into("<H", image, start + 16380, entry)
    image[start + entry % 16384:start + entry % 16384 + 3] = bytes([0x4C, entry % 256, 0xC0])
image[16:25] = bytes.fromhex("B9 10 80 8D 00 80 6C FC FF")
image[32:34] = bytes([9, 8])
digest = hashlib.sha1(image[16:]).hexdigest().upper()
(folder / "collection.nes").write_bytes(image)
(folder / "database.xml").write_text(f"""<nes20db>
  <game>
    <prgrom size="524288" sha1="{digest}"/>
    <chrram size="8192"/>
    <rom size="524288" sha1="{digest}"/>
    <pcb mapper="104" submapper="0" mirroring="V" battery="0"/>
    <console type="0" region="2"/>
  </game>
</nes20db>""")
PY
    dotnet run -c Release --project "$root/src/NesRecompiler.Cli" -- "$work/collection.nes" "$work/games" --full --database "$work/database.xml"
    rm "$work/database.xml" "$work/collection.nes"
    for slot in 01 02; do
        cd "$work/games/$slot"
        dotnet build Game.csproj -c Release -warnaserror
        dotnet bin/Release/net10.0/Game.dll rom.nes --record capture 4 --original | tee run.log
        grep -E 'NTSC frame=4 .* cycles=11673[4-6] ' run.log
    done
}

multi_region_collection_should_start_each_game_at_ntsc_rate
