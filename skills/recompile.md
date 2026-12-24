---
name: recompile
description: Turn a NES, Genesis or PlayStation game image into a standalone C# project, then read, run, check and release that project. Use when the user has a ROM or disc image, or asks what the files of a recompiled game are.
---

# Recompile a game to C#

One command turns a game image into a normal .NET 10 project. It has the same
layout idea on every console, so everything after the first command works the
same way. To change a game, continue with [mod.md](mod.md).

## 1. Make the project

```sh
nes-recompile IMAGE OUTPUT_FOLDER
```

From a source checkout, replace `nes-recompile` with
`dotnet run -c Release --project src/NesRecompiler.Cli --`. The command detects
the console. If it cannot, put `--target nes`, `--target genesis` or
`--target ps1` first.

| Console | Image | Useful options |
|---|---|---|
| NES | `.nes` | `--trace FRAMES 100=08 110=00` plays that many frames with buttons and gives readable routines, fields and rules. `--full` compiles every byte of the program and splits multicarts, but gives a compact project with fewer names |
| Genesis | `.bin`, `.md` | a project name as third argument |
| PlayStation | `.chd`, `.cue`, `.bin`, `.iso` | `--trace FRAMES` (3000 by default) and `--input FILE` find programs the game loads from the disc |

Rules that prevent the usual mistakes:

- The output folder must be empty. Never generate over a project that holds edits.
- The image is only read. Keep it, saves and captures out of version control.
- Code that the trace did not reach may be missing from the readable output. If
  a menu, battle or level matters, record buttons that go there and pass them
  with the trace.
- Fix a wrong result in the recompiler, never by hand in one game's output.
- Keep the printed counts. They show whether a second run found more.

## 2. What is where

| Path | What it is |
|---|---|
| `map.txt` | Read this first. Console, image digest, counts, where the code starts, build and test commands |
| `Recompiled/` | The game's own program as C# |
| `Recompiled/Data/` | Names of memory fields and tables |
| `Recompiled/Rules/` or `Rules/` | Small rules cut out of the program, such as "subtract 1 life". Present when some were found |
| `Runtime/` | The console: picture, sound, timers, controller ports |
| `Host/` | Window, sound output, `controls.json`, command line, mod loader |
| `Contracts/` | What a mod may use: `README.txt`, `Retro.Modding.dll`, `command.release.sh` and, when an amount was found, the sample mod `Extra/` |
| `resources/` | Pictures, palettes, sounds, when the console supports extracting them |
| `Program.cs`, `*.csproj` | Start of the program and the project |
| `command.play.sh` | Builds and plays |
| `command.release.sh` | Sends a version that needs no .NET to another folder or computer |

The `.tsv` files are indexes. Search them instead of reading the generated C#
from top to bottom.

| Question | File |
|---|---|
| Which file holds this routine? | `routines.tsv` |
| Who calls it, what does it call? | `transfers.tsv` |
| Who reads or writes this memory address? | `fields.tsv` |
| Which tables are read with an index? | `tables.tsv` |
| Which numbers can a mod change? | `rules.tsv` on PlayStation, `Contracts/README.txt` and `AmountRules.cs` on all |

Genesis has no `.tsv` indexes for these. Use
`genesis-recompile find-readers|find-writers IMAGE ADDRESS` and
`genesis-recompile inspect-routine IMAGE ADDRESS` in their place.

## 3. How to read the C#

1. Open `map.txt`, then the start file it names.
2. Find the place with an index or with a recorded run (section 5), not by
   guessing from names. Names contain an address. They do not say what the
   value means.
3. Prove a meaning before renaming. Change or watch the value in a run and
   compare with an unchanged run.

What the generator recovers: routines, loops, conditions, fields, tables, and
amounts the game adds or subtracts. What it cannot recover: the original names,
comments and intent.

| Console | How the code looks |
|---|---|
| NES | One method per routine, one `case` per instruction, `Program.Ram` fields. Physical ROM offset and CPU address differ, so keep both |
| Genesis | One method per routine, `machine.Instruction(ADDRESS)` before each step, typed views such as `Ram1000.Word02`. Some `goto` remain |
| PlayStation | One file per function with `if`, `while` and `switch`. A method returns the address of the next one. `FunctionX` is the start, `StepX` continues after a call, `LoopX` starts a loop. `Recompiled/LoadedNN/` holds programs loaded from the disc |

## 4. Build and play

```sh
./command.play.sh
```

The first start writes `controls.json`. Edit it to change keys and gamepad
buttons, then start again. No build is needed. Playing needs SDL2. Building
needs the .NET 10 SDK.

By hand, build with `dotnet build -c Release`, then:

| Console | Start |
|---|---|
| NES | `dotnet bin/Release/net10.0/Game.dll rom.nes --play` |
| Genesis | `dotnet bin/Release/net10.0/NAME.dll rom.bin` |
| PlayStation | `dotnet bin/Release/net10.0/Game.dll DISC --play` |

`--no-mods` starts the game without mods on every console.

## 5. Check that it works

A successful build does not prove that a game plays. Run it without a window,
with fixed buttons, and look at the pictures.

| Console | Command after `dotnet bin/Release/net10.0/...` | Buttons |
|---|---|---|
| NES | `Game.dll rom.nes --record FOLDER FRAMES --input FILE` | `FRAME=HEX_MASK`, for example `100=08` |
| Genesis | `NAME.dll --script FILE FOLDER rom.bin` | lines such as `wait 180`, `press start 8 120`, `shot title` |
| PlayStation | `Game.dll DISC --frames N --shots FOLDER --every N --input FILE` | `FRAME[-LAST] BUTTON`, for example `1900 Start` |

- The same input must give the same output twice.
- After regenerating, run the same input on the old and the new project and
  compare the files byte by byte. Look at every picture that differs.
- Report what was reached. "The title and first battle work" is true after such
  a run. "The game works" is not.

## 6. Release

Write the target once in `command.release.settings` beside the script:

```sh
target_host="user@computer"      # leave empty for a folder on this computer
target_folder="D:/games/my-game"
target_runtime="win-x64"         # or linux-x64
```

PlayStation also needs `disc="/path/to/game.chd"`. Then:

```sh
./command.release.sh show    # check the target first
./command.release.sh
```

It publishes a version that needs no .NET, adds the image and sends only changed
files. It leaves saves and installed mods alone. Close the game on the target
first. The release contains the user's game image, so never publish it.

The original game stays the clean base: it never contains or refers to a mod.
If mods make a mess, remove them or release this project into a new folder.

## Per console

**NES.** Games run with Dendy timing unless the image or `--database` says NTSC.
Code that a trace did not reach stops the game. Use a longer trace or `--full`.
Mod profiles use the SHA-256 of the image with its header. More in
`resources.howto/howto.nes-recovery.txt` and `resources.howto/howto.nes-full.txt`.

**Genesis.** Timing is approximate. `--extract SCRIPT FOLDER` writes pictures and
sounds as PNG and WAV, and the game loads edited ones from `resources/`. Mod
profiles use the SHA-1 of the ROM. More in
`resources.howto/howto.genesis-reference.txt`.

**PlayStation.** No console BIOS is needed, OpenBIOS is included. `--bios` uses a
dump. A game may consist of a small loader and larger programs on the disc. The
first is always converted, the others when the trace reaches them. Anything
missed is compiled from memory while the game runs, so it still plays but is not
in the C#. `list DISC` and `extract DISC FILE OUTPUT` read files from a disc.
Mod profiles use the SHA-256 of the boot program, printed in `map.txt`. More in
`resources.howto/howto.ps1.txt`.
