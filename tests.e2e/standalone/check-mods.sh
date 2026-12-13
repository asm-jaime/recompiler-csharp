#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cd "$work"
python3 - <<'PY'
from pathlib import Path
image = bytearray(16 + 16384 + 8192)
image[:6] = b"NES\x1a\x01\x01"
image[16:24] = bytes.fromhex("ad 80 80 85 02 4c 05 80")
image[16+0x80] = 4
image[16+0x3ffc:16+0x3ffe] = bytes.fromhex("00 80")
Path('image.nes').write_bytes(image)
PY
mkdir example
cat >example/Bot.csproj <<'PROJECT'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
</Project>
PROJECT
cat >example/GameplayV1.cs <<'MOD'
using System;

public sealed class GameplayV1(string settings)
{
    public void OnFrame(int frame, Span<byte> ram, Span<byte> pads)
    {
        if (frame == 1)
        {
            pads[0] |= 128;
        }
    }

    public void BeforeInstruction(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
    {
        registers[0] += byte.Parse(settings);
    }
}
MOD
dotnet build -c Release example
image=$(sha256sum image.nes | cut -d' ' -f1)
for layout in static trace; do
    options=(--static)
    if [[ $layout == trace ]]; then
        options=(--trace 2)
    fi
    dotnet run -c Release --project "$root/src/NesRecompiler.Cli" -- image.nes "$layout" "${options[@]}"
    grep -q 'nes.gameplay/1' "$layout/gameplay-mods.txt"
    dotnet build -c Release "$layout" -warnaserror
    base="$layout/bin/Release/net10.0"
    mkdir "$base/mods"
    cp example/bin/Release/net10.0/Bot.dll "$base/mods"
    echo "{\"contract\":\"nes.gameplay/1\",\"profiles\":{\"$image\":{\"settings\":\"7\",\"frame\":true,\"before\":[\"00003\"]}}}" >"$base/mods/Bot.json"
    game=(dotnet "$base/Game.dll" image.nes)
    "${game[@]}" --record "$layout-clean" 3 1=01 | grep 'RAM\[2\]=04'
    sha256sum "$base/mods/Bot.dll" | cut -d' ' -f1 >"$base/trusted-mods.txt"
    "${game[@]}" --record "$layout-modded" 3 1=01 | grep 'RAM\[2\]=0B'
    test "$(awk '{print $8}' "$layout-modded/frames.log" | paste -sd,)" = 81,01,01
    "${game[@]}" --record "$layout-disabled" 3 1=01 --no-mods
    diff -rq "$layout-clean" "$layout-disabled"
done
diff -rq static-modded trace-modded
sed -i 's/0x04,/0x05,/' trace/Recompiled/Data/Rom_00.cs
dotnet build -c Release trace -warnaserror
"${game[@]}" --no-mods --record edited 3 1=01 | grep 'RAM\[2\]=05'
"${game[@]}" --original --record original 3 1=01
diff -rq trace-clean original
