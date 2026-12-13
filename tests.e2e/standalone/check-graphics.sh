#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
python3 - "$work" <<'PY'
import sys
from pathlib import Path
image = bytearray(16 + 16384 + 8192)
image[:6] = b"NES\x1a\x01\x01"
image[16:24] = bytes.fromhex("a9 0a 8d 01 20 4c 05 80")
image[16 + 0x3ffd] = 0x80
image[16 + 16384] = 0x80
Path(sys.argv[1], "image.nes").write_bytes(image)
PY
dotnet run --project "$root/src/NesRecompiler.Cli" -c Release -- "$work/image.nes" "$work/game"
cd "$work/game"
cp ../image.nes rom.nes
test -f resources/graphics/sprites/chr-000.png
dotnet build -c Release -warnaserror
record() {
    dotnet bin/Release/net10.0/Game.dll rom.nes --record "../$1" 3
}
record baseline
printf '01 = 30 01 01\n' > resources/palettes/background-0.txt
record edited
test "$(od -An -tu1 -j61440 -N1 ../edited/pixels.bin | tr -d ' ')" = 48
test "$(od -An -tu1 -j61440 -N1 ../baseline/pixels.bin | tr -d ' ')" = 1
dotnet bin/Release/net10.0/Game.dll rom.nes --record ../original 3 --original
diff -rq ../baseline ../original
dotnet bin/Release/net10.0/Game.dll rom.nes --record ../no-mods 3 --no-mods
diff -rq ../edited ../no-mods
release() {
    ./command.release.sh --host local --folder "$work/installed" --runtime linux-x64
}
release
../installed/Game rom.nes --record ../published 3
cmp ../edited/pixels.bin ../published/pixels.bin
rm resources/palettes/background-0.txt
release
../installed/Game rom.nes --record ../restored 3
cmp ../baseline/pixels.bin ../restored/pixels.bin
cmp ../image.nes rom.nes
