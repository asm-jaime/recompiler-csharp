# NES / Dendy to C#

This project translates cartridge code into editable C#. The first working example runs
three instructions from an in-memory NROM cartridge. It loads `$2A`, stores it in zero
page and jumps to itself. A Dendy trace from NesHawk checks all eight CPU bus cycles.

Run the fast suite with the .NET 10 SDK.

```sh
dotnet test
```

No game files or emulator installation are needed. The optional
[Dendy comparison](resources.howto/howto.comparator.txt) uses a local BizHawk 2.11 release.

## How it works

1. [NromCartridge](src/NesRecompiler.Runtime/NromCartridge.cs) validates the iNES layout and resolves the reset vector.
2. [NesPipeline](src/NesRecompiler/Pipeline/NesPipeline.cs) discovers reachable instructions and emits C# with a CPU address and PRG offset map.
3. [The tests](tests/NesRecompiler.Tests/RecompiledProgramTests.cs) compile the source in memory and execute it against the [runtime](src/NesRecompiler.Runtime/RecompiledMachine.cs).

The compiler handles all 151 documented NES 6502 opcodes. NROM discovery
starts at reset, follows both branch paths, and queues subroutines and continuations.
Returns use the live CPU stack. Indirect transfers can only resume at compiled entries.
Unimplemented device accesses and undocumented opcodes stop with a diagnostic.
Dispatch checks the image SHA-256 and each instruction byte's mapping. The runtime
checks actual fetches against the generated code.

Mapper 4 support covers MMC3 boards with power-of-two PRG and CHR ROM sizes.
The compiler emits candidate instructions at each decodable PRG offset. This includes
data that looks like code. The live bank mapping chooses the method to run.
For instructions that span two banks, the dispatcher checks the mapped operand
offsets too. The first two columns of `instructions.tsv` show CPU addresses
and physical PRG offsets. Unvisited candidates go into `unresolved.tsv`.

The [CPU checks](resources.howto/howto.prove-an-instruction.txt) compare generated
C# and an independent test-only CPU against pinned register, RAM and bus traces.
The offline suite runs 94,544 cases per implementation. The extended suite runs
all 10,000 cases for each documented opcode. The optional NesHawk probe also
exercises a UxROM return after a bank change. Compiler support for UxROM is pending.

## Generate a project

Use an empty output directory outside the checkout. Supply extra known entry points
as hexadecimal CPU addresses after the output path when needed.

```sh
dotnet run -c Release --project src/NesRecompiler.Cli -- input.nes /tmp/nes-project
dotnet run -c Release --project /tmp/nes-project -- input.nes --play
```

The project includes the generated C#, instructions.tsv with CPU and physical
offsets, and runtime and host sources. Keep generated projects private. The
original image stays separate and is verified at runtime. The Linux window
requires SDL2 (`libSDL2-2.0.so.0`). Use Enter for Start, Shift for Select, arrows
for movement, X for A and Z for B. Space pauses, M mutes and Esc exits.
Two SDL2 game controllers can connect during play. Use the D-pad or left stick to move,
Start to start and Back for Select. A or Y presses NES A. B or X presses NES B.
Each stick axis activates at 12000 in either direction, about 37% of full
travel. Diagonals work. The D-pad takes priority on each pressed axis.
Keyboard and controller input combine for each player.
Battery-backed game saves go under the local application data directory
in `NesRecompiler/saves`, keyed by the image digest.

Omit `--play` for a one-frame smoke test or use
`--record directory frames [frame=buttons ...]` for headless replay.
The [comparator](resources.howto/howto.comparator.txt) checks the generated project
against NesHawk with the same input script.

## Select one game from a multicart

Generate one editable project for the base game. Keep parameter variants as
edits to that project. For a classic iNES multicart with a known independent
MMC3 game in contiguous banks, select its ranges explicitly. For example,
this takes PRG banks 2 and 3 and CHR bank 1.

```sh
dotnet run -c Release --project src/NesRecompiler.Cli -- multi.nes /tmp/one-game \
  --mmc3-banks 2 2 1 1 --trace 120
/tmp/one-game/command.play.sh
```

The four decimal values give the first PRG bank, PRG count, first CHR bank
and CHR count. Each section starts at bank zero. PRG units are 16 KiB and
CHR units are 8 KiB. This option writes a private `rom.nes` containing only
the selected banks and a fresh mapper 4 header. Its SHA-256 is checked at
launch. Keep it with the project and use it for comparisons. The source
cartridge stays unchanged.

Determine the ranges from the menu's bank writes and verify the selected
game's reset vector and gameplay. The CLI cannot infer a menu choice from
the filename. This assumes a self-contained game with standard MMC3 ROM
banking and no dependency on a trainer, battery, four-screen memory or
the outer mapper after reset. See `tests.e2e/standalone/check-selection.sh`.

## Find and edit the graphics

Open `resources/index.html` in the generated project. Click a pixel on a
recorded frame to find its sheet, tile coordinates, palette file and ink colors.
The recording always shows the original image. Edit the linked indexed PNG
or palette text and restart the game. Sprite and background sheets can differ
even if the game uses the same CHR tile. See the [graphics guide](resources.howto/howto.change-png-resource.txt).

## Generate from a replay

The CLI compiles the first C# pass with Roslyn and runs it on the Dendy bus.
Give it a gameplay script to identify more routines, table reads and visible tiles.

```sh
dotnet run -c Release --project src/NesRecompiler.Cli -- input.nes /tmp/nes-traced \
  --trace 900 80=08 90=00 420=80 470=81 490=00
```

Use the same frame and button syntax as `--record`. MMC3 defaults to 120 boot
frames. NROM defaults to static discovery. Pass `--static` to skip execution.
Static output has no replay frames or data read evidence. On MMC3 it labels
the power-on vectors and keeps other candidates in the fallback files.

Use `--trace` for NROM games with indirect jumps or data directly after a
branch. The compiler prepares candidates at each CPU address backed by PRG,
including mirrored entries. Only executed candidates become observed code.
An unsupported opcode on the live path still stops the trace. Keep the
unresolved files so paths outside the recording can run.

Start with `editing.txt`, `Recompiled/Reset.cs` and `Recompiled/Interrupts.cs`.
`Routines/` groups low-level C# methods by entry bank. `Data/` holds RAM
addresses and editable ROM tables. Use `tables.tsv` to find readers and
`transfers.tsv` for observed destinations. Keep `Dispatch/` and `Unresolved/`
for alternate banks and path coverage. A routine is an inferred grouping,
and each Step still executes one instruction or interrupt. See the
[readable output guide](resources.howto/howto.readable-output.txt).

## Gameplay mods

Generated games support `nes.gameplay/1` DLLs. A mod can read and change
work RAM and both controller masks each frame, or change RAM and A, X, Y
before selected instructions. A profile identifies the exact cartridge by
SHA-256 and uses physical PRG offsets so method renames preserve hooks.

Read [the mod guide](resources.howto/howto.gameplay-mods.txt), also copied
to `gameplay-mods.txt` in each new project. Mods run with the game's full
permissions. Only approve DLLs you trust. The game checks the local
`trusted-mods.txt` before loading DLLs from the adjacent `mods/` directory.
Use `--no-mods` to skip DLLs. Use `--original` to also bypass graphics,
palettes and data table overrides. Direct source edits and saves still apply.

## Play and release scripts

Place a private copy of the same image beside `Game.csproj` as `rom.nes`.
Run `bash command.play.sh --no-terminal` from the generated project.
On Windows use `command.play.ps1` with SDL2.dll available on PATH or in the
release cache. For a self-contained build, create a local `command.release.settings`
file beside the scripts. This file is sourced as Bash.

```sh
target_host="local"
target_folder="/tmp/dendy-release"
target_runtime="linux-x64"
```

Check the destination with `bash command.release.sh show`. Running
`bash command.release.sh` or `bash command.release.sh push` publishes a
self-contained build **including rom.nes and the editable resources**. Use only a private folder.
The script tracks changed files by host, folder and runtime. Use `--full`
after removing files from the destination. For SSH deployment, set
`target_host` to `user@host`. Windows uses `win-x64`, a path like
`D:/games/dendy` and the bundled SDL2 DLL. Start the installed game with
`play.bat` on Windows or `play.sh` on Linux. Linux requires system SDL2.

## Limits

Code in RAM, undocumented instructions and DMC sample playback are unsupported.
MMC3 IRQ timing approximates regular background and sprite pattern fetches.
Other mapper 4 variants, unusual PPU A12 transitions and CHR RAM on MMC3 remain unverified.
The PPU approximates sprite evaluation and register races. The mixer supplies
pulse, triangle and noise audio. Sound and video timing still need testing on
more cartridges.

See [starting.point.txt](starting.point.txt) for the architecture and
[the research report](resources.howto/recommendation.nes-recompiler.txt) for timing,
sources and estimates. Keep local cartridges under `resources.roms/`.
