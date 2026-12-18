# RetroRecompiler

Recompile retro games into **standalone C# projects you can play and mod**.
Change the rules, redraw sprites or build a bot. The game checks your
original ROM at launch and leaves it untouched.

## Supported consoles

| Console | Guide | AI agent skill |
| --- | --- | --- |
| NES · Famicom · Dendy | [Recompile and play](#recompile-and-play) | [`nes-recompiler`](skills/nes-recompiler/SKILL.md) |
| Sega Genesis · Mega Drive | [Genesis guide](resources.howto/howto.genesis-reference.txt) | [`genesis-recompiler`](skills/genesis-recompiler/SKILL.md) |

## Recompile and play

**Quick start: mod an NES game with an AI agent.** Download `nes-recompiler-linux-x64.zip`
or `nes-recompiler-win-x64.zip` from the
[latest release](https://github.com/asm-jaime/recompiler-csharp/releases/latest) and extract it.
Put your `.nes` file in its `rom` folder and run `./start.sh` (Windows: `powershell -ExecutionPolicy Bypass -File start.ps1`).
It installs whatever is missing on the first run.
Then open any AI agent in that folder and ask for a change in plain words.
`START.txt` in the kit explains each step.

For the command alone, download [NES Recompiler 2.2.1](https://github.com/asm-jaime/recompiler-csharp/releases/tag/v2.2.1)
for Linux or Windows x64. Extract the entire archive and keep `Templates/`
beside the executable. Use the .NET 10 SDK to build games and SDL2 for windowed play.

Version 2.0 brings both consoles to one command. `nes-recompile`
detects iNES and SEGA headers. Put `--target nes`
or `--target genesis` first if the header is ambiguous. Run
`nes-recompile --target genesis --help` for inspection commands.
Run these examples with the extracted command on your PATH and fresh output folders.
To build from source, replace `nes-recompile` with
`dotnet run --project src/NesRecompiler.Cli --` from the repository root.

**NES**

```sh
nes-recompile game.nes ../MyNesGame --trace 600
dotnet run -c Release --project ../MyNesGame -- game.nes --play
```

From a current source build, use `nes-recompile game.nes ../FullGame --full`
to compile all PRG offsets and execute code copied into RAM. This mode
generates a compact C# project without collecting a gameplay trace.
Use `--trace` for editable routine maps and gameplay recovery.

Full projects include the compiled NES runtime and its C# source.
To use edits in `Runtime/`, build from the generated project directory
with `dotnet build Game.csproj -c Release -p:BuildRuntimeFromSource=true`.
Removing `Contracts/NesRecompiler.Runtime.dll` also selects the source
build for subsequent commands.

Supported multicarts split automatically with `--full` or the default
command. Each detected game has its own numbered folder, `Game.csproj`
and `rom.nes`. Use the image from that folder when launching the game.

The splitter runs the menu on the shared runtime, saves its state and
tries controller inputs from the same starting point. It follows rows and
pages, then captures the selected banks, startup RAM and entry point as
each game takes over. If it cannot verify a complete set of selections or
reproduce the banking, it discards that attempt and tries the existing
cartridge extractors. A successful split tells you which path ran.

```sh
nes-recompile collection.nes ../Games --full
dotnet run -c Release --project ../Games/01 -- ../Games/01/rom.nes --play
```

For an incorrect cartridge header, append `--database /path/to/nes20db.xml`
after `--full`. The optional NES 2.0 database supplies board details only
for matching ROM payloads. For headerless images, also put `--target nes`
before the image path. The resulting project works without the database.

With `--full`, games marked NTSC or multi-region in the database or
NES 2.0 header run at NTSC speed. A matching database entry takes
precedence. Each split game inherits the cartridge's timing. Other
images use the Dendy clock, including PAL-only images for now.

**Genesis** · 68000 games, with approximate timing

```sh
nes-recompile game.bin ../MyGenesisGame MyGame
dotnet run -c Release --project ../MyGenesisGame -- game.bin
```

## Mod your game

Edit the C# in `Recompiled/` and rebuild, or load a separate DLL without
rebuilding the game. Only approve DLLs you trust. Launch with `--no-mods`
to disable them.

- **[Typed mods](resources.howto/howto.typed-mods.txt)** use `retro.gameplay/1` to change values the compiler recovers on both consoles. Each image needs a compatible profile.
- **[NES mods](resources.howto/howto.gameplay-mods.txt)** can change game rules and controller input. Existing `nes.gameplay/1` mods remain compatible.
- **[Genesis mods](resources.howto/howto.genesis-gameplay-mods.txt)** can control player two or recolor sprites. Press F12 to export graphics and sounds for editing.

### Trace a scene and edit its graphics

In a traced [NES project](resources.howto/howto.change-png-resource.txt), open
`resources/index.html` and pick a pixel to find its tile and palette. For
[Genesis](resources.howto/howto.genesis-change-png-resource.txt), start with
`resources/sources.txt` and the tile placements beside scripted screenshots.
Both targets let you edit PNGs and pack supported source changes into a new
cartridge image. Keep the original for play.

## AI agent skills

Install the matching [skill folder](skills/) in your coding agent, or point
it directly at the folder’s `SKILL.md`. The [NES skill](skills/nes-recompiler/SKILL.md)
now pairs each request with a first command and a runnable example. Start with
[movement choices](skills/nes-recompiler/references/rules.md),
[numbers](skills/nes-recompiler/references/example.md),
[data tables](skills/nes-recompiler/references/example-table.md) or
[enemy speed](skills/nes-recompiler/references/example-motion.md).
Both `trial.py` and `check.py` verify undo and report a `RESULT` line.

In independent trials, local Qwen4 passed all
starting lives, backdrop color and enemy rise speed runs and five of six
guard behavior runs. Check every result against your request.
