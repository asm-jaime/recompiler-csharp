#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

python3 - "$work" <<'PY'
from pathlib import Path
import sys

folder = Path(sys.argv[1])
image = bytearray(16 + 16384)
image[:5] = b"NES\x1a\x01"
program = bytes.fromhex("A9 A9 8D 00 02 A9 41 8D 01 02 A9 85 8D 02 02 A9 02 8D 03 02 A9 60 8D 04 02 20 00 02 EE 01 02 20 00 02 4C 22 80")
image[16:16+len(program)] = program
image[-3] = 0x80
(folder / "original.nes").write_bytes(image)
image[17] ^= 1
(folder / "changed.nes").write_bytes(image)
PY

dotnet run -c Release --project "$root/src/NesRecompiler.Cli" -- "$work/original.nes" "$work/game" --full
cd "$work/game"
dotnet build Game.csproj -c Release -warnaserror
run=(dotnet bin/Release/net10.0/Game.dll)
"${run[@]}" ../original.nes | grep -F 'RAM[2]=42'
if "${run[@]}" ../changed.nes > ../wrong-image.txt 2>&1; then exit 1; fi
grep -F 'SHA-256 mismatch' ../wrong-image.txt
test -z "$(find . -iname '*.nes' -print -quit)"

function full_project_should_build_with_the_bundled_runtime_and_with_source_alone() {
    test -f Runtime/NromCartridge.cs
    cmp Contracts/NesRecompiler.Runtime.dll bin/Release/net10.0/NesRecompiler.Runtime.dll
    mv Contracts/NesRecompiler.Runtime.dll ../runtime.dll
    dotnet clean Game.csproj -c Release
    dotnet build Game.csproj -c Release -warnaserror
    "${run[@]}" ../original.nes | grep -F 'RAM[2]=42'
}

full_project_should_build_with_the_bundled_runtime_and_with_source_alone
