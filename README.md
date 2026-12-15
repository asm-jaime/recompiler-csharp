# RetroRecompiler

Recompile retro games into **standalone C# projects you can play and mod**.
Change the rules, redraw sprites or build a bot. The game checks your
original ROM at launch and leaves it untouched.

## Supported consoles

| Console | Guide | AI agent skill |
| --- | --- | --- |
| NES · Famicom · Dendy | [NES guide](NES.md) | [`nes-recompiler`](skills/nes-recompiler/SKILL.md) |
| Sega Genesis · Mega Drive | [Genesis guide](resources.howto/howto.genesis-reference.txt) | [`genesis-recompiler`](skills/genesis-recompiler/SKILL.md) |

## Recompile and play

Use the .NET 10 SDK to build and SDL2 for windowed play. Run the commands
below from the repository root with a fresh output folder, or download the
[prebuilt NES tools](https://github.com/asm-jaime/recompiler-csharp/releases).

The current source and locally built archives use one command for both
targets. `nes-recompile` detects iNES and SEGA headers. Put `--target nes`
or `--target genesis` first if the header is ambiguous. Run
`nes-recompile --target genesis --help` for inspection commands.

**NES** · NROM and selected MMC3 cartridges

```sh
dotnet run --project src/NesRecompiler.Cli -- game.nes ../MyNesGame --trace 600
dotnet run -c Release --project ../MyNesGame -- game.nes --play
```

**Genesis** · 68000 games, with approximate timing

```sh
dotnet run --project src/GenesisRecompiler.Cli -- game.bin ../MyGenesisGame MyGame
dotnet run -c Release --project ../MyGenesisGame -- game.bin
```

## Mod your game

Edit the C# in `Recompiled/` and rebuild, or load a separate DLL without
rebuilding the game. Only approve DLLs you trust. Launch with `--no-mods`
to disable them.

- **[Typed mods](resources.howto/howto.typed-mods.txt)** can change recovered amounts across consoles. Each image needs a compatible profile.
- **[NES mods](resources.howto/howto.gameplay-mods.txt)** can change game rules and controller input. Open `resources/index.html` to find and edit sprites.
- **[Genesis mods](resources.howto/howto.genesis-gameplay-mods.txt)** can control player two or recolor sprites. Press F12 to export graphics and sounds for editing.

## AI agent skills

Install the matching [skill folder](skills/) in your coding agent, or point
it directly at the folder’s `SKILL.md`. Try this in a generated game project.

> Find what controls movement speed. Make a reversible mod and compare the same replay with and without it.
