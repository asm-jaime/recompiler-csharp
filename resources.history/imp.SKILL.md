---
name: nes-to-csharp
description: Turns a NES, Famicom or Dendy ROM (.nes) into a running, readable C# game, and fixes the recompiler itself when a ROM fails. Use when the user wants to convert, port, decompile or recompile a NES game to C#, when a ROM does not convert or the converted game crashes or looks wrong, or when they want the generated code cleaned up or named.
---

# NES ROM to readable C#

Take a ROM the user owns and turn it into a readable C# game. The recompiler is
unfinished, so expect new ROMs to fail at first. Fixing the recompiler is part of this job.

Recompiler source: https://github.com/asm-jaime/recompiler-csharp

## Before you start

All paths here are relative to the project folder, which holds `rom/` and `recompiler-csharp/`.

Look for a file named `.installed` in the project folder.

- If it exists, setup is done. Do not open INSTALL.md.
- If it is missing, follow [INSTALL.md](INSTALL.md) once. It creates the file at the end.

## Rules

- Build the recompiler from source. Never use prebuilt binaries.
- Never commit, upload or share the ROM, the generated C# or recordings of the game.
- Never edit the user's original ROM file. Work on a copy in `rom/`.
- Fix problems in the recompiler, not in one game's generated C#.
- Do not push to GitHub unless the user asks.

## Work without asking

A request to convert a ROM includes permission for all the recompiler work it needs, whatever
its size: new cartridge chips, header formats, sound channels, CPU behavior and refactoring.
Do not stop to present a plan, an estimate or a "should I?" question. Say in a sentence or two
what is missing and what you are adding, then do it. After each fix, convert again, and keep
going until the game runs.

Keep existing work safe while you do this. Create a new local branch on top of whatever is
there, including uncommitted fixes, and put each game in its own new folder.

Stop and ask only if:

- the ROM is missing or damaged
- continuing would delete or overwrite the user's work, publish something or need a password
- you have tried several different fixes for the same problem and none worked. Then report what
  you tried and what you found

## 1. Make it run

Build the recompiler, convert the ROM, then build the game. `game` must be a new folder.

```sh
dotnet build recompiler-csharp/src/NesRecompiler.Cli -c Release
recompiler-csharp/src/NesRecompiler.Cli/bin/Release/net10.0/nes-recompile rom/NAME.nes game --trace 1320 100=08 110=00
cp rom/NAME.nes game/rom.nes
dotnet build game/Game.csproj -c Release
```

`--trace 1320` plays 1320 frames to discover code. `100=08` sets the buttons from frame 100,
in hex: A 01, B 02, Select 04, Start 08, Up 10, Down 20, Left 40, Right 80. `110=00`
releases them. Add the codes together to hold several buttons.

Then replay a long session. Put one `FRAME=BUTTONS` change per line in `input.txt`, with no
frame later than the last one. Press Start through the menus, then move and attack.

```sh
dotnet game/bin/Release/net10.0/Game.dll game/rom.nes --record recording 6000 --input input.txt
```

`recording/pixels.bin` holds 61440 bytes per frame, 256 x 240, one palette index per pixel.
The colors are in `game/Runtime/DisplayPalette.cs`. Turn frames from different moments into
images and look at them. To play in a window, run the same `Game.dll` with `game/rom.nes --play`.

This step is done when the long session finishes and the frames look right.
"No crash" does not mean "correct". Say what you did not check, such as sound or later levels.

### When a ROM fails

1. Use the ROM and the trace to find out what the game is actually doing. Do not guess from
   the error message.
2. Read `recompiler-csharp/AGENTS.md` and follow its code and test rules. Work on a local branch.
3. If the fix is a major feature, such as a new cartridge chip, split it into small steps that
   can each be tested. Then build it. Its size is not a reason to stop.
4. Reproduce the problem in a small test that contains no game data. Watch it fail.
5. Fix the recompiler in a general way, run all the tests, and convert the ROM again into a
   new folder.

Known gaps at the time of writing: only cartridges without a mapper chip (NROM, mapper 0) and
some MMC3 cartridges (mapper 4) are supported, and files with an NES 2.0 header are rejected.
Check the source, because this may have changed. If the ROM needs something missing, add it.
Changing the mapper number in the header does not add support. Games run at Dendy speed, about
50 frames per second.

## 2. Make it readable with compiler passes

**Planned. Check what exists in `recompiler-csharp/src` first. Do this step when the user wants
readable code. If a pass is missing, build it without asking.**

Do not clean up generated C# by hand or with the LLM. Improve a pass, so every game benefits.
Passes work on the recompiler's instruction list and the trace, not on C# text. Their order:

1. Join instructions into whole methods, with calls as method calls.
2. Remove flag calculations that nothing reads.
3. Turn A, X and Y shuffling into local variables and expressions.
4. Turn branches into `if`, `while` and `for`.

Convert only what is provably safe. Leave routines with stack tricks, unresolved jumps or
timing-sensitive hardware writes in their original form. Both forms run side by side. Start
with routines that only touch RAM. Keep 8-bit wraparound, including in zero-page addresses.

After each pass, replay the same input and compare RAM, picture and sound with the original.
If anything differs, fix the pass or leave that routine unconverted.

## 3. Add names

**Partly planned. `--names FILE` works today only for names the recompiler wrote to
`names.json`, and some games do not get that file. Naming any routine or RAM address still
has to be built.**

Do this after the passes, when the replay matches. This is the LLM's job, because it needs
judgment about what things mean.

- Name only the routines and RAM the user cares about.
- Use evidence from the code and the trace, such as "counts down, then the enemy disappears".
- Return only a names file keyed by address, such as RAM `0x40` to `enemyTimer` and routine
  `0x9A20` to `KillEnemy`. For routines, use the ROM offset too, because banks reuse CPU
  addresses. The tool applies the names everywhere. Do not rename things by editing code.
- If the evidence is weak, leave the address unnamed. A wrong name misleads more than none.
- The tool must reject invalid and duplicate names. Rebuild and replay to confirm that
  nothing changed.

## 4. Make it repeatable

The same ROM, recompiler commit, trace inputs and names file should give the same C#. Once the
user agrees to commit the recompiler fixes, record:

- the ROM's SHA-256
- the recompiler commit
- the exact trace inputs
- the names file
- a SHA-256 of the generated C#

Redesigned routines and mods go on top as separate patches. Rewrite a routine with the LLM only
when the user wants it redesigned.

## Report

Tell the user how far the game got, what you changed in the recompiler, the test results, what
you did not check, and the command to play it.
