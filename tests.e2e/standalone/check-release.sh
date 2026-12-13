#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

python3 - "$work" <<'PY'
from pathlib import Path
import sys
image = bytearray(16 + 16384)
image[:5] = b"NES\x1a\x01"
image[16:19] = bytes([0x4c, 0, 0x80])
image[16 + 0x3ffd] = 0x80
Path(sys.argv[1], 'test.nes').write_bytes(image)
PY
dotnet run -c Release --project "$root/src/NesRecompiler.Cli" -- "$work/test.nes" "$work/game"
cd "$work/game"
test -x command.play.sh
test -f command.play.ps1
test -x command.release.sh
cp ../test.nes rom.nes
printf 'target_host=local\ntarget_folder="%s"\ntarget_runtime=linux-x64\n' "$work/local game" > command.release.settings
./command.release.sh show | grep -F "$work/local game"
./command.release.sh
cmp rom.nes "$work/local game/rom.nes"
export SDL_VIDEODRIVER=dummy SDL_AUDIODRIVER=dummy
"$work/local game/play.sh" 3 | grep 'frame=3 '
./command.play.sh --no-terminal 2 | grep 'frame=2 '
./command.release.sh release | grep 'up to date'
printf "\n" >> rom.nes
./command.release.sh push | grep "push: 1 changed"
cmp rom.nes "$work/local game/rom.nes"
./command.release.sh --full | grep 'push:'
test ! -f "$work/local game/command.release.settings"
