# Make one kind of enemy rise twice as fast

> Make the second kind of floating enemy rise twice as fast. Keep the other enemy and the player unchanged.

Use this example for any request about how fast an actor moves: rise, fall, walk, fly, faster or slower.
There are only two search steps. `actors.py` finds the RAM byte that holds each actor's position.
`speed.py` then tries every data byte that feeds those positions, one at a time, in a private copy.
It measures how fast each actor really moves and ranks the edits. You do not need to read code.

Start in an empty folder in Bash. Set `skill` to the absolute path of the tools/nes folder and `cli` to the
absolute path of the `nes-recompile` executable. In your own task, the game folder already exists, so
skip the first three commands and use your game folder and its `gameplay-input.txt`.

```sh
S="$skill/scripts"
python3 "$S/make_motion_fixture.py"
```

```text
The fixture is ready in motion.nes.
```

Trace the image for nine frames while the player holds Right (`1=80`).

```sh
"$cli" motion.nes motion --trace 9 1=80
```

```text
Tracing generated C# for 9 Dendy frames
```

Copy the image into the game folder and save the same input, so every replay uses it.

```sh
cp motion.nes motion/rom.nes && printf '1=80\n' | tee motion/gameplay-input.txt
```

```text
1=80
```

## 1. Find each actor's position byte

Record frames 1 to 9 and list the actors whose Y position changes. Rising and falling change Y.
Walking left or right changes X, so use `X` instead of `Y` for those requests.
In a real game, use the frame range of the scene, for example `1 520`.

```sh
python3 "$S/actors.py" motion sample 1 9 Y --approve-test | sed -n '/^Actors by RAM/,/^Details/p'
```

```text
ram 0300 group 0300+0 Y 160->152 sprite slots 1 writers 0001B 00097
ram 0301 group 0300+1 Y 192->176 sprite slots 2 writers 00020 00097
```

There is one line per actor. Many sprite slots can draw one actor; that is normal.
Two enemies rise: RAM `0300` moves from 160 to 152 and RAM `0301` from 192 to 176.
The second enemy is `0301`. Actors of the same kind usually sit next to each other,
such as `009C`, `009D` and `009E`. Pass all of them when the request names all of them.

## 2. Measure every candidate edit

Pass the RAM bytes to change, `--faster` or `--slower`, and the number of frames to replay.
Use `--keep` for RAM that must not change at all, such as the other actors and the player.
The output folder must be new, or the same folder from the same command.

```sh
python3 "$S/speed.py" motion speed 0301 --faster --keep 0300 0010 --frames 9 --approve-test
```

```text
00101:02:04 Table_00100 faster speed x2.00 other actors - other RAM bytes 0
00101:02:01 Table_00100 slower speed x0.50 other actors - other RAM bytes 0
00100:01:02 Table_00100 other change speed x1.00 keep changed on 8 frames (0300 0010) other actors 0300 other RAM bytes 1
00100:01:00 Table_00100 other change speed x1.00 keep changed on 8 frames (0300 0010) other actors 0300 other RAM bytes 1
Best 00101:02:04 Table_00100 speed x2.00 other actors -
```

Each line is one edit `PRG:OLD:NEW`. `speed x2.00` means the actor moved twice as fast as in the clean game.
`other actors -` means no other actor's position changed. Edits that break `--keep` are listed last.
The `Best` line is the edit to use. Here it doubles the second enemy's step from 2 to 4.

On a real game the search takes a few minutes. When it prints `Not finished`, run the same command
again. It keeps its earlier measurements and continues. When it prints no `Best` line, no single byte
worked. Try a different frame window, fewer RAM addresses or [investigate](investigate.md).

## 3. Make the private copy and test it

Make a separate copy of the game with just the best edit.

```sh
python3 "$S/edit.py" copy motion faster --table 00101:02:04
```

```text
00101:02:04 Table_00100 readers 00094
```

Test the copy against the clean game. `--ram FRAME:ADDRESS:OLD:NEW` checks single values. Here the
second enemy reaches `A0` instead of `B0` on frame 9, while the first enemy, the player X and the timer stay the same.

```sh
python3 "$S/check.py" motion faster check --frames 9 --change pixels ram --keep audio frames \
  --ram 1:0301:C0:C0 2:0301:BE:BC 9:0301:B0:A0 9:0300:98:98 9:0010:28:28 9:0051:08:08 --approve-test
```

```text
RAM OK 1:0301:C0:C0
RAM OK 2:0301:BE:BC
RAM OK 9:0301:B0:A0
RAM OK 9:0300:98:98
RAM OK 9:0010:28:28
RAM OK 9:0051:08:08
Selected checks passed.
RESULT: changed. Undo exact.
```

`RESULT: changed. Undo exact.` means the edit works and the clean game still plays exactly as before.
Stop editing here and write the report: the edit, the measured speed, what stayed the same, and that
undo means playing the original game folder instead of the copy.

You can also compare the clean replays yourself.

```sh
cd motion && python3 "$S/inspect_game.py" compare ../check/before ../check/restored --expect same
```

```text
{
  "equal": true,
```
