#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

python3 - "$work" <<'PY'
import sys
from pathlib import Path

image = bytearray(16 + 16384 + 8192)
image[:7] = b"NES\x1a\x01\x01\x02"
program = bytes.fromhex("ee 00 60 a9 01 8d 16 40 ad 16 40 29 01 f0 f7 85 02 4c 06 80")
image[16:16 + len(program)] = program
image[16 + 0x3ffd] = 0x80
Path(sys.argv[1], "pad.nes").write_bytes(image)
PY

dotnet run -c Release --project "$root/src/NesRecompiler.Cli" -- "$work/pad.nes" "$work/game"
dotnet build "$work/game" -c Release -warnaserror
cd "$work"
export XDG_DATA_HOME="$work/data"
export SDL_AUDIODRIVER=dummy
timeout 20 xvfb-run -a bash -eu <<'RUN'
dotnet game/bin/Release/net10.0/Game.dll pad.nes --play > first.log &
pid=$!
window=$(xdotool search --sync --onlyvisible --name 'Dendy' | head -1)
xdotool windowfocus "$window"
sleep 0.3
xdotool keydown x
sleep 0.25
xdotool keyup x
xdotool key Escape
wait "$pid"
grep 'RAM\[2\]=01' first.log
RUN
save=$(find "$work/data" -name '*.sav' -print -quit)
test "$(od -An -tu1 -N1 "$save" | tr -d ' ')" = 1
SDL_VIDEODRIVER=dummy dotnet game/bin/Release/net10.0/Game.dll pad.nes --play 4 | grep 'frame=4 '
test "$(od -An -tu1 -N1 "$save" | tr -d ' ')" = 2
