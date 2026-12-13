#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

python3 - "$work" <<'PY'
import sys
from pathlib import Path

out = Path(sys.argv[1])
image = bytearray(16 + 16384 + 8192)
image[:6] = b"NES\x1a\x01\x01"
image[16:23] = bytes([0xa9, 0x42, 0x85, 2, 0x4c, 4, 0x80])
image[16 + 0x3ffd] = 0x80
(out / "original.nes").write_bytes(image)
image[17] ^= 1
(out / "changed.nes").write_bytes(image)
PY

generate() {
    dotnet run -c Release --project "$root/src/NesRecompiler.Cli" -- "$work/original.nes" "$work/game"
}

generate
cd "$work/game"
dotnet build -c Release -warnaserror
run=(dotnet bin/Release/net10.0/Game.dll)
"${run[@]}" ../original.nes | grep 'RAM\[2\]=42'
if "${run[@]}" ../changed.nes > ../wrong-image.txt 2>&1; then exit 1; fi
grep 'SHA-256 mismatch' ../wrong-image.txt
if generate > ../overwrite.txt 2>&1; then exit 1; fi
grep 'preserve edits' ../overwrite.txt
test -z "$(find . -iname '*.nes' -print -quit)"
