#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

mod_release_should_preserve_the_game_and_load_only_present_packages() {
    cd "$work"
    python3 - <<'PY'
from pathlib import Path
image = bytearray(16 + 16384 + 8192)
image[:6] = b"NES\x1a\x01\x01"
image[16:27] = bytes.fromhex("a9 2a 85 02 a9 06 85 03 4c 08 80")
image[16 + 0x3ffd] = 0x80
Path('sample.nes').write_bytes(image)
PY
    dotnet run -c Release --project "$root/src/NesRecompiler.Cli" -- sample.nes game --trace 3
    cp -r "$root/skills/nes-recompiler/templates" "mod sources"
    cd game
    cp ../sample.nes rom.nes
    local target="$work/published game"
    local image
    image=$(sha256sum rom.nes | cut -d' ' -f1)
    printf 'target_host=local\ntarget_folder="%s"\ntarget_runtime=linux-x64\n' "$target" > command.release.settings
    echo "{\"contract\":\"nes.gameplay/1\",\"profiles\":{\"$image\":{\"before\":[\"00002\"],\"settings\":\"42,3\"}}}" > "../mod sources/Decision/Decision.json"
    echo "{\"contract\":\"nes.gameplay/1\",\"profiles\":{\"$image\":{\"frame\":true,\"settings\":\"1,02,03\"}}}" > "../mod sources/Follow/Follow.json"

    test ! -e command.mod.sh
    local decision="$work/mod sources/Decision/command.release.sh"
    local follow="$work/mod sources/Follow/command.release.sh"
    for script in "$decision" "$follow"; do
        cp "$root/skills/nes-recompiler/templates/command.release.sh" "$script"
        cp command.release.settings "$(dirname "$script")/"
    done
    "$decision" package
    test "$(unzip -Z1 "../mod sources/Decision/artifacts/Decision.zip" | sort | paste -sd,)" = Decision.dll,Decision.json
    test ! -e "$target"
    ./command.release.sh
    test -x "$target/play-no-mods.sh"
    test -x command.play-no-mods.sh
    test -s command.play-no-mods.ps1
    local game=("$target/Game" "$target/rom.nes" --record)
    "${game[@]}" ../baseline 3
    sha256sum "$target/Game.dll" "$target/rom.nes" > ../game-hashes
    printf '%064d' 0 > "$target/trusted-mods.txt"
    mv rom.nes ../hidden.nes
    "$decision" release
    "$follow" push
    "$decision" release
    sha256sum -c ../game-hashes
    test "$(grep -Ec '^[[:xdigit:]]{64}$' "$target/trusted-mods.txt")" = 3
    grep -qx '0\{64\}' "$target/trusted-mods.txt"
    "${game[@]}" ../both 3 | grep 'RAM\[2\]=03'
    test "$(tail -1 ../both/frames.log | awk '{print $8}')" = 80
    export SDL_VIDEODRIVER=dummy SDL_AUDIODRIVER=dummy
    "$target/play.sh" 3 | grep 'RAM\[2\]=03'
    "$target/play-no-mods.sh" 3 | grep 'RAM\[2\]=2A'
    "${game[@]}" ../bypass 3 --no-mods
    diff -rq ../baseline ../bypass
    mv "$target"/mods/Decision.{dll,json} "$target/mods-disabled/"
    mv ../hidden.nes rom.nes
    ./command.release.sh --full
    test ! -e "$target/mods/Decision.dll"
    "${game[@]}" ../one 3 | grep 'RAM\[2\]=2A'
    test "$(tail -1 ../one/frames.log | awk '{print $8}')" = 40
    mv "$target"/mods-disabled/Decision.{dll,json} "$target/mods/"
    "${game[@]}" ../restored 3
    diff -rq ../both ../restored
    "$decision" --host local --folder "$PWD/bin/Release/net10.0"
    ./command.play.sh --no-terminal 3 | grep 'RAM\[2\]=03'
    ./command.play-no-mods.sh --no-terminal 3 | grep 'RAM\[2\]=2A'
    mv bin/Release/net10.0/mods/Decision.{dll,json} bin/Release/net10.0/mods-disabled/
    ./command.play.sh --no-terminal 3 | grep 'RAM\[2\]=2A'
}

mod_release_should_preserve_the_game_and_load_only_present_packages
