---
name: nes-recompiler
description: Recompile a supplied NES, Famicom or Dendy cartridge into a standalone C# game with nes-recompile. Investigate generated code and RAM, create reversible nes.gameplay/1 mods for AI, controls and game rules, edit sprites and palettes, and compare game replays. Use directly in a generated game folder.
---

# NES Recompiler

Resolve scripts, templates and references relative to this skill. Keep the user's ROM, generated code, profiles, recordings and saves private. Use a separate folder for each base game. Preserve edits and use a new output folder when regenerating.

For an existing game, read `map.txt` first. Follow [Find a decision](references/investigate.md) to the relevant file and verify the baseline with `dotnet run -c Release --project Facts -- rom.nes`. Older projects can start with `editing.txt`, `gameplay-mods.txt`, `Program.cs` and `Recompiled/`. Building, inspecting and modding that game require no CLI installation. Check `Host/GameMods.cs` for the supported contract in older games.

## Generate a project

Locate `nes-recompile` on PATH or run `python3 scripts/install.py` to print the per-user path. Compare `--version` with `VERSION`. On Windows use `py -3` and `nes-recompile.exe`. If installation is needed and authorized, run the installer with `--from-dir DIRECTORY` for local archives and checksums.txt, or `--install` for the matching GitHub release. Python 3.9+ suffices. Both check SHA-256 and require a fresh destination. Use `--destination DIRECTORY` to keep another version intact.

Use the full CLI path and the user's actual image. The standalone CLI runs without the SDK. Building the game or a mod needs the .NET 10 SDK.

```sh
nes-recompile "/path/to/input.nes" "/path/to/game" --trace 600 100=08 110=00
cd "/path/to/game"
dotnet build Game.csproj -c Release
dotnet bin/Release/net10.0/Game.dll "/path/to/input.nes" --record baseline 600 100=08 110=00 --original
```

Choose a trace that reaches the requested event. Without options NROM uses static discovery and MMC3 traces 120 frames. Use a trace for indirect jumps or embedded data. For a known independent MMC3 subgame put `--mmc3-banks firstPRG countPRG firstCHR countCHR` before `--trace` using verified 8 KiB PRG and 1 KiB CHR bank ranges. Use the resulting rom.nes as the game's identity. With regular input, copy the unchanged image to rom.nes beside Game.csproj for the play scripts. Other mappers, undocumented opcodes and DMC playback can stop execution.

## Work on a game

- [Find a decision](references/investigate.md) using recorded RAM, instruction maps, table readers and physical bank offsets.
- [Build and undo a gameplay DLL](references/mods.md) with the Decision or Follow template. Test each mod against the intended image before combining mods.
- [Change art and palettes](references/graphics.md) using the tile finder and layer-specific resources.
- [Verify and deliver](references/verification.md) with matched replays and explicit rollback.

Report paths, tested input, the observed change and its limits, and exact launch and undo commands. Distinguish a successful build from observed gameplay.
