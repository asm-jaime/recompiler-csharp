# RetroRecompiler

Turn NES, Sega Genesis and PlayStation games into **standalone C# projects you
can read, play and mod**. Your original image is only read, never changed.

| Console | Images | State | Guide |
| --- | --- | --- | --- |
| NES · Famicom · Dendy | `.nes` | most complete | [recovery](resources.howto/howto.nes-recovery.txt), [full mode and multicarts](resources.howto/howto.nes-full.txt) |
| Sega Genesis · Mega Drive | `.bin`, `.md` | approximate timing | [Genesis](resources.howto/howto.genesis-reference.txt) |
| PlayStation | `.chd`, `.cue`, `.bin`, `.iso` | early, four games tested | [PlayStation](resources.howto/howto.ps1.txt) |

## Start

Download the ZIP for Linux or Windows from the
[latest release](https://github.com/asm-jaime/recompiler-csharp/releases/latest)
and extract it. Building games needs the .NET 10 SDK, playing needs SDL2.

**NES with an AI agent.** Put your `.nes` file in `rom/` and run `./start.sh`
(Windows: `powershell -ExecutionPolicy Bypass -File start.ps1`). It installs what
is missing. Then open an AI agent in that folder and ask for a change.

**Any console.** Run the command in the `cli` folder, `./nes-recompile` on Linux
or `.\nes-recompile.exe` on Windows. It detects the console.

```sh
./nes-recompile game.nes ../MyNesGame --trace 600
./nes-recompile game.bin ../MyGenesisGame MyGame
./nes-recompile game.chd ../MyDiscGame
```

Then play. The game folder also has `command.play.sh`.

```sh
dotnet run -c Release --project ../MyNesGame -- game.nes --play
dotnet run -c Release --project ../MyGenesisGame -- game.bin
dotnet run -c Release --project ../MyDiscGame -- game.chd --play
```

PlayStation games need no BIOS dump. From source, replace `./nes-recompile` with
`dotnet run -c Release --project src/NesRecompiler.Cli --`.

## Read and mod

Open `map.txt` in the game folder first. It tells where the code starts and which
files list routines, memory fields and rules.

Two skills explain everything for people and AI agents, for every console:

- [skills/recompile.md](skills/recompile.md): make a project, find your way in it, play, check, release.
- [skills/mod.md](skills/mod.md): make a separate mod, prove it, release it, undo it.

More guides: [controls](resources.howto/howto.controls.txt),
[number mods](resources.howto/howto.typed-mods.txt),
[NES mods](resources.howto/howto.gameplay-mods.txt),
[Genesis mods](resources.howto/howto.genesis-gameplay-mods.txt),
[NES graphics](resources.howto/howto.change-png-resource.txt),
[Genesis graphics](resources.howto/howto.genesis-change-png-resource.txt) and
[NES helper scripts](tools/nes/guides/start.md).

Mods are DLLs with full rights on your computer. Approve only those you trust.
`--no-mods` starts any game without them.
