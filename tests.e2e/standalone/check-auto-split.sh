#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
python3 - "$work" <<'PY'
from pathlib import Path
from struct import pack_into
import sys

folder = Path(sys.argv[1])
image = bytearray(16 + 2 * 262144)
image[:8] = b"NES\x1a\x20\x00\x81\x60"
for index in range(2):
    start = 16 + (index + 1) * 262144 - 16384
    entry = 0xC010 + index * 16
    pack_into("<H", image, start + 16380, entry)
    image[start + entry % 16384:start + entry % 16384 + 7] = bytes([0xA9, 0x42 + index, 0x85, 2, 0x4C, entry % 256 + 4, 0xC0])
(folder / "invalid.nes").write_bytes(image)
image[16:25] = bytes.fromhex("B9 10 80 8D 00 80 6C FC FF")
image[32:34] = bytes([9, 8])
(folder / "collection.nes").write_bytes(image)
PY
dotnet run -c Release --project "$root/src/NesRecompiler.Cli" -- "$work/collection.nes" "$work/games" --full
test ! -f "$work/games/Game.csproj"
test -f "$work/games/01/rom.nes"
test -f "$work/games/02/rom.nes"
test "$(find "$work/games" -name Game.csproj | wc -l)" -eq 2
for slot in 01 02; do
    cd "$work/games/$slot"
    dotnet build Game.csproj -c Release -warnaserror
    expected=43
    if [[ "$slot" == 02 ]]; then expected=42; fi
    dotnet bin/Release/net10.0/Game.dll rom.nes | grep -F "RAM[2]=$expected"
    if dotnet bin/Release/net10.0/Game.dll "$work/collection.nes"; then exit 1; fi
done
if dotnet run -c Release --no-build --project "$root/src/NesRecompiler.Cli" -- "$work/invalid.nes" "$work/unsafe" --full; then exit 1; fi
test ! -e "$work/unsafe"
if dotnet run -c Release --no-build --project "$root/src/NesRecompiler.Cli" -- "$work/collection.nes" "$work/games" --full; then exit 1; fi
test -f "$work/games/02/rom.nes"
