#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

controller_choices_should_run_independently_after_the_menu_is_removed() {
    python3 - "$work" <<'PY'
from pathlib import Path
import sys

folder = Path(sys.argv[1])
image = bytearray(16 + 4 * 32768 + 4 * 8192)
image[:8] = bytes.fromhex("4e 45 53 1a 08 04 20 40")

def write(bank, address, data):
    offset = 16 + bank * 32768 + address - 0x8000
    image[offset:offset + len(data)] = data

write(0, 0xFFFC, bytes.fromhex("00 81"))
write(0, 0x8100, bytes.fromhex("""
    78 d8 a2 05 bd 00 82 9d 00 03 ca 10 f7 4c 20 81
"""))
write(0, 0x8120, bytes.fromhex("""
    2c 02 20 10 fb a9 01 8d 16 40 a9 00 8d 16 40
    a2 08 ad 16 40 4a 66 11 ca d0 f7
    a5 12 a6 11 86 12 c9 00 f0 03 4c 20 81
    a5 11 29 08 f0 03 4c a0 81
    a5 11 29 20 d0 03 4c 20 81
    e6 10 a5 10 c9 03 90 04 a9 00 85 10 4c 20 81
"""))
write(0, 0x81A0, bytes.fromhex("a5 10 49 5a 85 23 a6 10 bd c0 81 4c 00 03"))
write(0, 0x81C0, bytes.fromhex("23 31 12"))
write(0, 0x8200, bytes.fromhex("8d ff 9f 4c 80 80"))
write(0, 0x9FFF, bytes([255]))
for bank in range(1, 4):
    write(bank, 0x8080, bytes([0xA5, 0x23, 0x85, 2, 0xA9, bank, 0x85, 3, 0x4C, 0x88, 0x80]))
    image[16 + 4 * 32768 + bank * 8192] = bank
(folder / 'menu.nes').write_bytes(image)
PY
    dotnet run -c Release --project "$root/src/NesRecompiler.Cli" -- "$work/menu.nes" "$work/games" --full | tee "$work/generate.log"
    grep -F 'Controller menu' "$work/generate.log"
    test ! -e "$work/games/Game.csproj"
    test "$(find "$work/games" -name Game.csproj | wc -l)" -eq 3
    rm "$work/menu.nes"
    for slot in 01 02 03; do
        cd "$work/games/$slot"
        dotnet build Game.csproj -c Release -warnaserror
        dotnet bin/Release/net10.0/Game.dll rom.nes --record capture 3 --original
    done
    python3 - "$work/games" <<'PY'
from pathlib import Path
import sys

for slot, bank, graphics, argument in [(1, 2, 3, 0x5A), (2, 3, 1, 0x5B), (3, 1, 2, 0x58)]:
    game = Path(sys.argv[1]) / f"{slot:02}"
    ram = (game / 'capture/ram.bin').read_bytes()
    rom = (game / 'rom.nes').read_bytes()
    assert len(ram) == 3 * 2048
    assert ram[-2046:-2044] == bytes([argument, bank])
    assert rom[-8192] == graphics
PY
}

controller_choices_should_run_independently_after_the_menu_is_removed
