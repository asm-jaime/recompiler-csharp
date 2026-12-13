#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
python3 - "$work" <<'PY'
import sys
from pathlib import Path
image = bytearray(16 + 32768 + 8192)
image[:7] = b"NES\x1a\x02\x01\x40"
image[16:16+32768] = bytes([2]) * 32768
image[16+0x7ffc:16+0x7ffe] = bytes.fromhex("00 e0")
image[16:22] = bytes.fromhex("ad 80 80 85 02 60")
image[16+0x80] = 0xea
start = 16 + 24576
code = bytes.fromhex("20 00 80 a9 01 8d 16 40 ad 16 40 29 01 f0 04 a9 42 85 02 4c 08 e0")
image[start:start+len(code)] = code
Path(sys.argv[1], 'image.nes').write_bytes(image)
PY
dotnet run -c Release --project "$root/src/NesRecompiler.Cli" -- "$work/image.nes" "$work/game" --trace 2
cd "$work/game"
test -s Recompiled/Reset.cs
test -s Recompiled/Routines/Bank_00/Routine_00000_8000.cs
test -s Recompiled/Unresolved/Bank_03.cs
grep -q Ram.Ram_0002 Recompiled/Routines/Bank_00/Routine_00000_8000.cs
grep -q '00080' tables.tsv
dotnet build -c Release -warnaserror
game=(dotnet bin/Release/net10.0/Game.dll ../image.nes)
"${game[@]}" --record ../neutral 3 | grep 'RAM\[2\]=EA'
"${game[@]}" --record ../unseen 3 2=01 | grep 'RAM\[2\]=42'
sed -i 's/0xEA,/0x36,/' Recompiled/Data/Rom_00.cs
dotnet build -c Release -warnaserror
"${game[@]}" --record ../edited 3 | grep 'RAM\[2\]=36'
