---
name: nes-recompiler
description: Recompile a supplied NES, Famicom or Dendy image. Trace game code and data. Mod players, enemies, bosses, rules, music, colors or tiles. Test changes and undo.
---

# NES modding

The game folder holds a game that nes-recompile turned into C#, plus its `rom.nes`.
The scripts in this skill's `scripts/` folder search the game, write mod code, build,
test and package. Call them with their full path, for example
`python3 /full/path/to/nes-recompiler/scripts/mod.py`. Below, `SKILL` means that path.

Do not start by reading game files or generated C#. They are large and use up your steps.
Run the first command instead. It reads the game for you and prints the next command.
If you only have a ROM and no game folder, follow [generate](references/generate.md).

## 1. Find your row and run its first command

`game` is the game folder. `mod` is a new, empty folder for your mod, outside the game.
Read the example for your row before you start. It shows every command and its output.

| The request is about | First command | Example |
|---|---|---|
| an actor's left or right choice: turn around, run away, chase | `python3 SKILL/scripts/mod.py move game mod` | [rules](references/rules.md) |
| a number the game starts with or adds: lives, a count, a step | `python3 SKILL/scripts/mod.py list game mod --number OLD` | [number](references/example.md) |
| a value in the game's data: a color, a speed pattern, a damage amount | `python3 SKILL/scripts/find.py game value HEX` | [table](references/example-table.md) |
| how fast an actor moves: rise, fall, walk or fly faster or slower | `python3 SKILL/scripts/actors.py game scratch/base FIRST LAST Y --approve-test`, then `speed.py` | [motion](references/example-motion.md) |
| art or tiles | `python3 SKILL/scripts/find.py game slot N` | [graphics](references/graphics.md) |
| music or sound | `python3 SKILL/scripts/find.py game sound` | [music](references/music.md) |

`OLD` is the number the game uses now, in decimal. `HEX` is the value in hexadecimal.
If no row fits, run `python3 SKILL/scripts/mod.py list game mod` to see every rule the
game offers, or [find where it happens](references/investigate.md).
If `list` prints no typed targets, the game is older: use [legacy DLLs](references/mods.md).

## 2. Make one change

Follow the example. A mod from `mod.py` becomes a separate ZIP. A data edit from `edit.py`
is a private copy of the game. Change one thing at a time.

## 3. Write down what should happen

Before testing, write two short lines: one case that should change and one case that
should stay the same, for example `frame 300, slot 2, moving left -> moving right` and
`frame 410, slot 1, other row -> unchanged`. `move` checks your condition against the
observed choices and prints both lists with the dx and dy range it changes. If it changes
nothing, or changes rows the request excludes, run `move` again with the same mod folder
and a better condition. It replaces the files. Do not edit the generated code by hand.

## 4. Test

For a mod: `python3 SKILL/scripts/trial.py game mod scratch/run1 --approve-test`.
For a private copy: `check.py` as the [table example](references/example-table.md) shows.

The trial builds the mod and its ZIP, plays the same input without and with the mod, then
removes the mod and checks that everything returns to the original. This is the install
test: no other install is needed. Use a new test folder (`scratch/run2`, `scratch/run3`)
for each new try.

## 5. Stop and report

When the test prints `RESULT: changed` and the change matches your two lines, stop. Do not
edit the mod again. Report the ZIP path, what changed and from which frame, what stayed
the same, and how to disable it: move the DLL and JSON out of `mods/` beside Game.dll and
restart. If trial prints `RESULT: no effect`, fix the condition and test again.

A build, a load message or "files differ" does not prove the request. Say what you did
not check. [Read trial output](references/verification.md) · [Package and install](references/mods.md)
