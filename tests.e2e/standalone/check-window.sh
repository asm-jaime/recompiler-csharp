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
program = bytes.fromhex("ee 00 60 a9 01 8d 16 40 a9 00 8d 16 40 a2 08 "
                        "ad 16 40 4a 66 03 ca d0 f7 a5 03 f0 e7 85 02 4c 03 80")
image[16:16 + len(program)] = program
image[16 + 0x3ffd] = 0x80
Path(sys.argv[1], "pad.nes").write_bytes(image)
PY

dotnet run -c Release --project "$root/src/NesRecompiler.Cli" -- "$work/pad.nes" "$work/game"
dotnet build "$work/game" -c Release -warnaserror
cd "$work"
export XDG_DATA_HOME="$work/data"
export SDL_AUDIODRIVER=dummy
timeout 30 xvfb-run -a bash -eu <<'RUN'
keyboard_should_send_the_expected_controller_mask() {
    local key=$1 expected=$2
    dotnet game/bin/Release/net10.0/Game.dll pad.nes --play > "$key.log" &
    local pid=$!
    local window
    window=$(xdotool search --sync --onlyvisible --name 'Dendy' | head -1)
    xdotool windowfocus "$window"
    sleep 0.15
    if [[ ${3:-hold} == tap ]]; then
        kill -STOP "$pid"
        xdotool key --delay 0 "$key"
        kill -CONT "$pid"
        sleep 0.15
    else
        xdotool keydown "$key"
        sleep 0.3
        xdotool keyup "$key"
    fi
    xdotool key Escape
    wait "$pid"
    echo "$key expected $expected, $(cat "$key.log")"
    grep -qF "RAM[2]=$expected" "$key.log"
}
keyboard_should_send_the_expected_controller_mask z 01
save=$(find "$XDG_DATA_HOME" -name '*.sav' -print -quit)
test "$(od -An -tu1 -N1 "$save" | tr -d ' ')" = 1
SDL_VIDEODRIVER=dummy dotnet game/bin/Release/net10.0/Game.dll pad.nes --play 4 | grep 'frame=4 '
test "$(od -An -tu1 -N1 "$save" | tr -d ' ')" = 2

keyboard_should_send_the_expected_controller_mask x 02
keyboard_should_send_the_expected_controller_mask m 04
keyboard_should_send_the_expected_controller_mask Return 08
keyboard_should_send_the_expected_controller_mask Up 10
keyboard_should_send_the_expected_controller_mask Down 20
keyboard_should_send_the_expected_controller_mask Left 40
keyboard_should_send_the_expected_controller_mask Right 80
keyboard_should_send_the_expected_controller_mask Shift_L 04
keyboard_should_send_the_expected_controller_mask Shift_R 04
keyboard_should_send_the_expected_controller_mask F10 00
keyboard_should_send_the_expected_controller_mask Return 08 tap
keyboard_should_send_the_expected_controller_mask KP_Enter 08
keyboard_should_send_the_expected_controller_mask KP_Enter 08 tap
keyboard_should_send_the_expected_controller_mask z 01 tap
keyboard_should_send_the_expected_controller_mask x 02 tap
keyboard_should_send_the_expected_controller_mask m 04 tap
RUN
