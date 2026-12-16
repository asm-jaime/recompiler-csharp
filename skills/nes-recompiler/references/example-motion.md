# Make one kind of enemy rise twice as fast.

> Make the second kind of floating enemy rise twice as fast. Keep the other enemy and the player unchanged.

Start in an empty folder in Bash. Set `skill` to the absolute path of the skill folder and `cli` to the absolute path of the `nes-recompile` executable. Review the generated projects before running commands with `--approve-test`.

The fixture uses slot 0 for the player and slots 1 and 2 for the two enemy types. The player’s X coordinate is at `0010` and the frame timer is at `0051`. Each `--ram` check uses `FRAME:ADDRESS:OLD:NEW`. The frame number is decimal and the other three values are hexadecimal.

```sh
S="$skill/scripts"
python3 "$S/make_motion_fixture.py"
```

```text
The fixture is ready in motion.nes.
```

Trace `motion.nes` for nine frames with `1=80` so the player holds Right during all eight movement updates.

```sh
"$cli" motion.nes motion --trace 9 1=80
```

```text
NES Dendy | 35464 CPU cycles/frame | 27392 first frame
Tracing generated C# for 9 Dendy frames
```

Copy the image into `motion` and save `1=80` so every replay uses the same image and input.

```sh
cp motion.nes motion/rom.nes && printf '1=80\n' | tee motion/gameplay-input.txt
```

```text
1=80
```

Record frames 1 through 9 and search the Y coordinates because a rising sprite moves to smaller Y values.

```sh
python3 "$S/actors.py" motion sample 1 9 Y --approve-test | awk '/^slot=/ {print $1, $2, $6, $7, $8, $9}'
```

```text
slot=1 Y ram 0300 group 0300+0
slot=2 Y ram 0301 group 0300+1
```

Follow RAM `0301` because slot 2 matches the second entry in the enemy position array at `0300`.

```sh
python3 "$S/flow.py" motion 0301
```

```text
00097 Recompiled/Interrupts.cs:27 X=01? reader 00094 Table_00100 LoadY 0311 Increment 0010
```

Writer `00097` uses the result of reader `00094`, so check the type byte at `0311` that `LoadY` uses to index `Table_00100`.

```sh
python3 - <<'PY'
from pathlib import Path
ram = Path("sample/ram.bin").read_bytes()
for address in (0x0310, 0x0311, 0x0300, 0x0301, 0x0010, 0x0051):
    print(f"{address:04X}", ram[address::2048].hex(" "))
PY
```

```text
0310 00 00 00 00 00 00 00 00 00
0311 01 01 01 01 01 01 01 01 01
0300 a0 9f 9e 9d 9c 9b 9a 99 98
0301 c0 be bc ba b8 b6 b4 b2 b0
0010 20 21 22 23 24 25 26 27 28
0051 00 01 02 03 04 05 06 07 08
```

The second enemy has type `01` throughout, so add `01` to the table’s PRG offset `00100` and look up `00101`.

```sh
python3 "$S/find.py" motion table 00101
```

```text
Table_00100 PRG=00101 also instruction=False
Recompiled/Data/Rom_00.cs:8 value=02
reader PRG=00094 CPU=8094 SubtractWithCarry AbsoluteY 8100 Recompiled/Interrupts.cs:26
```

Reader `00094` subtracts `02` from the Y coordinate, so change just that byte to `04` in a separate copy.

```sh
python3 "$S/edit.py" copy motion faster --table 00101:02:04
```

```text
00101:02:04 Table_00100 readers 00094
```

After eight updates from `C0`, expect the second enemy to reach `A0` instead of `B0` while the first enemy, the player and the timer still read `98`, `28` and `08`.

```sh
python3 "$S/check.py" motion faster check --frames 9 --change pixels ram --keep audio frames \
  --ram 1:0301:C0:C0 2:0301:BE:BC 9:0301:B0:A0 9:0300:98:98 9:0010:28:28 9:0051:08:08 --approve-test
```

```text
First difference {'ram.bin': 2, 'pixels.bin': 2, 'frames.log': None, 'events.log': 285, 'audio.pcm': None}
RAM OK 1:0301:C0:C0
RAM OK 2:0301:BE:BC
RAM OK 9:0301:B0:A0
RAM OK 9:0300:98:98
RAM OK 9:0010:28:28
RAM OK 9:0051:08:08
Selected checks passed.
```

RAM and pixels first change on frame 2, so return to `motion` and compare the clean replay that `check.py` saved in `restored` with `before`.

```sh
cd motion && python3 "$S/inspect_game.py" compare ../check/before ../check/restored --expect same
```

```text
{
  "equal": true,
  "first": {
    "ram.bin": null,
    "pixels.bin": null,
    "frames.log": null,
    "events.log": null,
    "audio.pcm": null
  }
}
```

The result `"equal": true` confirms that all five files match, so you can keep using `motion` for the original speeds.
