#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cd "$work"

python3 - <<'PY'
from pathlib import Path

program = bytes.fromhex("""
    78 d8 a2 ff 9a a9 20 8d 00 03 a9 e0 8d 01 03 a9 70 85 10 a9 80 8d 00 20 4c 18 80
    e6 00 a9 01 8d 16 40 a9 00 8d 16 40 a0 08 ad 16 40 4a 26 11 88 d0 f7 a5 11 29 01 f0 02 e6 10
    a2 01 bd 00 03 c5 10 90 04 a9 ff d0 02 a9 01 9d 10 03 18 bd 00 03 7d 10 03
    9d 00 03 8a 0a 0a a8 bd 00 03 99 03 02 ca 10 d9 40
""")
image = bytearray(16 + 16384 + 8192)
image[:6] = b"NES\x1a\x01\x01"
image[16:16+len(program)] = program
image[16+0x3ffa:16+0x4000] = bytes.fromhex("1b 80 00 80 1b 80")
Path("image.nes").write_bytes(image)
PY
echo '{"ChooseStep_00049_8049":"Step","ChooseStep_00049_8049.Value_0300":"Position"}' >names.json
dotnet run -c Release --project "$root/src/NesRecompiler.Cli" -- image.nes game --names names.json --trace 10
grep -q Gameplay/README.txt game/map.txt
cp -R game/Gameplay ContextMod
sed -i '/return result;/i\        if (entry.Index == 1 \&\& entry.Position > state.Value_0010)\n        {\n            return 1;\n        }' ContextMod/Rule.cs
dotnet build ContextMod -c Release -warnaserror
cd game
dotnet build Game.csproj -c Release -warnaserror
out=bin/Release/net10.0
mkdir "$out/mods"
cp "../ContextMod/$out/ContextMod.dll" ../ContextMod/ContextMod.json "$out/mods/"
sha256sum "$out/mods/ContextMod.dll" | cut -c1-64 >"$out/trusted-mods.txt"
game=(dotnet "$out/Game.dll" ../image.nes --record)
"${game[@]}" before 10 --input gameplay-input.txt --no-mods
"${game[@]}" after 10 --input gameplay-input.txt
mv "$out/mods" "$out/mods-disabled"
"${game[@]}" undo 10 --input gameplay-input.txt
for file in ram.bin frames.log events.log pixels.bin audio.pcm; do
    cmp "before/$file" "undo/$file"
done
python3 - <<'PY'
from pathlib import Path

a, b = (Path(run, "ram.bin").read_bytes() for run in ("before", "after"))
assert len(a) == len(b) == 20480
assert a[:2048] == b[:2048]
for frame in range(1, 10):
    start = frame * 2048
    original, edited = (data[start:start+2048] for data in (a, b))
    assert {i for i in range(2048) if original[i] != edited[i]} == {0x311, 0x301, 0x207}
    assert (original[0x311], edited[0x311]) == (255, 1)
    assert original[0x207] == original[0x301] == 224 - frame
    assert edited[0x207] == edited[0x301] == 224 + frame
PY
