#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cd "$work"
python3 - <<'PY'
from pathlib import Path
program = bytearray([2]) * 32768
program[0x6000:0x6007] = bytes.fromhex("a9 31 85 02 4c 04 e0")
program[0x7ffc:0x7ffe] = bytes.fromhex("00 e0")
graphics = bytes([0x35]) * 8192
Path("multi.nes").write_bytes(b"NES\x1a\x04\x02" + bytes(10) + bytes(32768) + program + bytes(8192) + graphics)
Path("expected.nes").write_bytes(b"NES\x1a\x02\x01\x40" + bytes(9) + program + graphics)
PY
dotnet run -c Release --project "$root/src/NesRecompiler.Cli" -- multi.nes game --mmc3-banks 2 2 1 1 --trace 2
cmp expected.nes game/rom.nes
test -s game/Recompiled/Reset.cs
test ! -e game/resources/graphics/sprites/chr-008.png
dotnet run -c Release --project game -- game/rom.nes | grep 'RAM\[2\]=31'
