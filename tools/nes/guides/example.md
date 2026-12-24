# Example: change a number the game uses

Request: "The counter grows by 3 every frame. Make it grow by 4. Keep the clock unchanged."

Use this path for lives, a starting amount, a step size or any other number that
`mod.py list` offers as an `amount` or `pair` target. The result is a separate mod ZIP.

Work in an empty folder with Bash. Set `skill` to the tools/nes folder and `cli` to the
nes-recompile path. The last command needs approval to run the mod in a test copy.

```sh
S="$skill/scripts"
python3 "$S/make_fixture.py"
"$cli" pulse.nes pulse --trace 6
cp pulse.nes pulse/rom.nes
python3 "$S/mod.py" list pulse kit/Extra --number 3
```

The request says the number is 3 now, so list only targets that use 3:

```text
Targets whose number is 3. Pick the one the request is about.
amount.ram-50.u8.add-3/1 uint Replace(uint original)
```

`amount.ram-50.u8.add-3/1` adds 3 to RAM 0050. For lives, use the number of lives the game
starts with, for example `--number 5`, and pick the `pair` or `amount` target it prints. If
several targets print, try the first one and check the RAM line after the trial.

```sh
python3 "$S/mod.py" new pulse kit/Extra amount.ram-50.u8.add-3/1 --value 4
python3 "$S/trial.py" pulse kit/Extra check --approve-test
```

`--value 4` is decimal. The trial builds the ZIP, plays without and with the mod, then
removes it. Its last lines show the result:

```text
0050  2..6  03 -> 04
RESULT: changed from frame 2. Undo exact.
```

`0050 2..6 03 -> 04` is the proof: RAM 0050 used to get 03 and now gets 04, from frame 2 on.
For lives, look for a byte that changes from the old number of lives to the new one. If no
RAM line shows the old and new number, the target was wrong: run the steps again with a new
mod folder and the next target.

| Check | Expected |
|---|---|
| Frame 1 | same |
| RAM 0050 at frame 2 | 03 -> 04 |
| RAM 0051 clock | 0 to 5 in both runs |
| Undo | five files identical |
| ZIP | kit/Extra/artifacts/Extra.zip |
