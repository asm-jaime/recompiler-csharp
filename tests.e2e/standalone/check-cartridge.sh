#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
dotnet build -c Release "$root/src/NesRecompiler.Cli"
cli="$root/src/NesRecompiler.Cli/bin/Release/net10.0/nes-recompile.dll"
cd "$work"
python3 - <<'PY'
from pathlib import Path

nes = bytearray(16 + 16384 + 8192)
nes[:6] = b"NES\x1a\x01\x01"
nes[16:19] = bytes.fromhex("4c 00 80")
nes[16 + 0x3ffd] = 0x80
bank = 16 + 16384
nes[bank] = 0x80
Path("original.nes").write_bytes(nes)
nes[bank + 1024] = 0x80
Path("expected.nes").write_bytes(nes)

genesis = bytearray(0x500)
genesis[:8] = bytes.fromhex("00fffe00 00000200")
genesis[0x100:0x104] = b"SEGA"
caller = bytes.fromhex("227c 00000380 6100 0038 4e75")
helper = bytes.fromhex("33fc 8f02 00c00004 23fc 40200002 00c00004")
helper += bytes.fromhex("23d9 00c00000") * 16 + bytes.fromhex("4e75")
genesis[0x200:0x200 + len(caller)] = caller
genesis[0x240:0x240 + len(helper)] = helper
genesis[0x380] = 0x30
Path("original.bin").write_bytes(genesis)
genesis[0x3a0] = 0x30
Path("expected.bin").write_bytes(genesis)
PY
dotnet "$cli" --target genesis original.bin genesis Example
dotnet "$cli" --target nes original.nes nes
dotnet build -c Release -warnaserror genesis
dotnet build -c Release -warnaserror nes
pack() {
    dotnet genesis/bin/Release/net10.0/Example.dll --pack-cartridge "$1.bin" original.bin "${@:2}"
    dotnet nes/bin/Release/net10.0/Game.dll original.nes --pack-cartridge "$1.nes" "${@:2}"
}
pack clean
cp genesis/resources/graphics/rom/000380.png genesis/resources/graphics/rom/0003A0.png
cp nes/resources/graphics/shared/chr-000.png nes/resources/graphics/shared/chr-001.png
pack changed
pack bypass --original
rm genesis/resources/graphics/rom/0003A0.png nes/resources/graphics/shared/chr-001.png
pack restored
for extension in bin nes; do
    cmp "expected.$extension" "changed.$extension"
    for mode in clean bypass restored; do
        cmp "original.$extension" "$mode.$extension"
    done
done
