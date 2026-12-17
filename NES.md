# NES / Dendy to C#

Turn a supported NES, Famicom or Dendy image into a standalone, editable C# game.
The runtime targets Dendy timing. The source build supports NROM, MMC1, UxROM, CNROM, MMC3 and AxROM within the limits below.
See [limits](#limits) before choosing a game. Supply your own cartridge image.

## One command for both consoles

`nes-recompile` also accepts Genesis / Mega Drive images. The command
detects iNES and SEGA headers even when the extension is misleading. Put
`--target nes` or `--target genesis` first for ambiguous headers. Check
the printed timing before comparing recordings. Genesis timing is approximate.

```sh
./nes-recompile --target genesis analyze /path/to/input.bin
./nes-recompile /path/to/input.bin /path/to/genesis MyGame
dotnet run -c Release --project /path/to/genesis -- /path/to/input.bin
```

## Release 2.2.1

**Quick start: mod an NES game with an AI agent.** Download `nes-recompiler-linux-x64.zip`
or `nes-recompiler-win-x64.zip` from the
[latest release](https://github.com/asm-jaime/recompiler-csharp/releases/latest) and extract it.
Put your `.nes` file in its `rom` folder and run `./start.sh` (Windows: `powershell -ExecutionPolicy Bypass -File start.ps1`).
It installs whatever is missing on the first run.
Then open any AI agent in that folder and ask for a change in plain words.
`START.txt` in the kit explains each step.

The kit holds the CLI, the skill, `START.txt`, `AGENTS.md` and `CLAUDE.md` for
agents, an empty `rom` folder and `start.sh` or `start.ps1`. The start script installs
the .NET 10 SDK, Python and SDL2 if needed, then converts and builds the game.
`play` plays it or a changed copy, and `install MOD.zip`
shows a tested mod's SHA-256, asks, and installs and trusts it.

## Release 2.0.1

Version 2.0.0 was tagged but never published because its Windows check failed.
Version 2.0.1 fixes that: lookups print generated source paths with forward
slashes on Windows. It also adds `speed.py` to the NES skill. Give it the RAM
positions that `actors.py` found and `--faster` or `--slower`. It tries each
data byte that feeds those positions in a private copy, replays the same input
and ranks the edits by measured speed. Edits that change the player or other
actors rank last.

## Changes since 1.0.1

Since 1.0.1, both CLI archives have gained Genesis support and
[typed mods](https://github.com/asm-jaime/recompiler-csharp/blob/v2.2.1/resources.howto/howto.typed-mods.txt). Both consoles expose
recovered values through `retro.gameplay/1`. Some NES games also expose
movement choices and checks. Existing [`nes.gameplay/1` mods](#gameplay-mods)
remain compatible.

To edit a scene, trace until it appears and open `resources/index.html`.
Pick a pixel to find its tile and palette. Check `resources/graphics/uses.tsv`
for other places the trace saw that tile. Edit a shared CHR sheet to change
the source or a layer sheet to change only sprites or backgrounds.
Use `--pack-cartridge` to save shared CHR edits to a new image.

The revised NES skill pairs each request with one first command and a
runnable example. Follow the full command in `SKILL.md` for your game.

| Request | First command | Worked example |
| --- | --- | --- |
| Change a movement choice. | `mod.py move game mod` | [rules.md](https://github.com/asm-jaime/recompiler-csharp/blob/v2.2.1/skills/nes-recompiler/references/rules.md) |
| Change a number such as starting lives. | `mod.py list game mod --number OLD` | [example.md](https://github.com/asm-jaime/recompiler-csharp/blob/v2.2.1/skills/nes-recompiler/references/example.md) |
| Find a color in a data table. | `find.py game value HEX` | [example-table.md](https://github.com/asm-jaime/recompiler-csharp/blob/v2.2.1/skills/nes-recompiler/references/example-table.md) |
| Make an actor move faster or slower. | `actors.py game scratch/base FIRST LAST Y --approve-test`, then `speed.py` | [example-motion.md](https://github.com/asm-jaime/recompiler-csharp/blob/v2.2.1/skills/nes-recompiler/references/example-motion.md) |

Use `trial.py` for a mod DLL and `check.py` for an edited copy. Both verify
that undo restores all five replay files byte for byte and print a `RESULT`
line in the final report. Check the observed change against the request.

An independent judge evaluated the skill with local Qwen4 35B (q4) through
OpenCode, three or six fresh runs per request. It passed 5 of 6 guard behavior
runs, 3 of 3 starting lives runs and 3 of 3 backdrop color runs. With `speed.py`
it passed 3 of 3 enemy rise speed runs on a real game; before, it passed none.
Two of those three runs kept testing the correct copy until they ran out of
steps instead of writing a final report.

### Install the release

Use the [release archives](https://github.com/asm-jaime/recompiler-csharp/releases/tag/v2.2.1)
or a local release folder. Check the ZIP against `checksums.txt` using `sha256sum`
or PowerShell `Get-FileHash`. Extract the entire archive into a new directory.

| Archive | Contents |
| --- | --- |
| `nes-recompiler-linux-x64.zip` | `start.sh`, `rom/`, the `nes-recompile` command in `cli/` and the skill in `skills/`. |
| `nes-recompiler-win-x64.zip` | `start.ps1`, `rom/`, the `nes-recompile.exe` command in `cli/` and the skill in `skills/`. |

From the extracted `cli` folder on Linux, run the commands below. On Windows
use `.\nes-recompile.exe` in PowerShell. Keep the output outside the extracted
folder. Choose a fresh directory for each generation.

```sh
./nes-recompile --version
./nes-recompile /path/to/input.nes /path/to/game --trace 600 100=08 110=00
dotnet build /path/to/game/Game.csproj -c Release
dotnet /path/to/game/bin/Release/net10.0/Game.dll /path/to/input.nes --play
```

Generation runs without an SDK. Building a game or mod needs the .NET 10 SDK.
Windowed play needs SDL2. For headless testing replace `--play` with
`--record before 600 100=08 110=00`. This presses Start at frame 100 and
releases it at 110. Adjust the inputs to reach the scene of interest.

Extract the skill ZIP into your coding agent’s skills directory or ask it
to read `nes-recompiler/SKILL.md` from the extracted folder. Keep the
scripts and references alongside it. The skill works without the source checkout.

Run `python3 scripts/install.py --from-dir /path/to/release` from inside the
skill for offline CLI installation, or use `--install` for the matching GitHub
release. Both verify the archive. Use Python 3.9+ or `py -3` on Windows.

## Build from source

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

The compiler handles 151 documented and 93 unofficial NES 6502 opcodes. NROM discovery
starts at reset, follows both branch paths, and queues subroutines and continuations.
Returns use the live CPU stack. Indirect transfers can only resume at compiled entries.
Unimplemented device accesses and the 12 CPU-halting JAM encodings stop with a diagnostic.
Dispatch checks the image SHA-256 and each instruction byte's mapping. The runtime
checks actual fetches against the generated code.

### Cartridge support

| Mapper | Board | Switching and limits |
| --- | --- | --- |
| 0 | NROM | 16 or 32 KiB PRG and 8 KiB CHR ROM or RAM |
| 1 | MMC1 | Serial control, paired or split PRG and CHR, single-screen and horizontal/vertical mirroring, outer PRG selection up to 512 KiB and banked PRG RAM |
| 2 | UxROM | Switch the lower 16 KiB, keep the final 16 KiB fixed |
| 3 | CNROM | Fixed PRG with switchable 8 KiB CHR ROM |
| 4 | MMC3 | Switch 8 KiB PRG and 1 or 2 KiB CHR pages, including 8 KiB writable CHR RAM, PRG RAM protection, mirroring and filtered PPU A12 interrupts |
| 7 | AxROM | Switch 32 KiB PRG and choose a single nametable |
| 71 | Camerica | Classic 256 KiB PRG with CHR RAM and fixed mirroring. Writes at $C000–$FFFF select the lower 16 KiB. The final 16 KiB stays fixed. |

The loader checks power-of-two ROM sizes and section bounds. Classic iNES
defaults to bus conflicts on mappers 2 and 3 and no conflict on mapper 7.
NES 2.0 submappers 1 and 2 on these boards explicitly disable and enable
conflicts. Mapper 1 accepts NES 2.0 submapper 0. MMC1 uses the declared
PRG RAM size for extra RAM banks. Older headers often omit this information.

Mapper 4 accepts 16 KiB through 2 MiB PRG with extended bank numbers above
512 KiB. Up to 256 KiB CHR ROM is addressable. A larger CHR chip needs board
wiring information. Check the dump and mapper before trying such a cartridge.
Classic iNES defaults to Sharp MMC3. NES 2.0 mapper 4 submappers 0 through 5
select Sharp, MMC6, fixed mirroring, MC-ACC, NEC and T9552 respectively.
The loader accepts common linear NES 2.0 ROM and RAM sizes for these boards.
It rejects unsupported size extensions and mixed CHR ROM/RAM configurations.

For the automated [compatibility report](resources.howto/howto.nes-compatibility.txt),
use a private collection directory. Each run counts loading, compiling, booting,
pictures and visible responses to player input separately.

### Generated execution

The compiler emits candidate instructions at each decodable PRG offset. This includes
data that looks like code. The live bank mapping chooses the method to run.
For instructions that span two banks, the dispatcher checks the mapped operand
offsets too. The first two columns of `instructions.tsv` show CPU addresses
and physical PRG offsets. Unvisited candidates go into `unresolved.tsv`.

The [CPU checks](resources.howto/howto.prove-an-instruction.txt) compare generated
C# and an independent test-only CPU against pinned register, RAM and bus traces.
The offline suite runs 94,544 cases per implementation. The extended suite runs
all 10,000 cases for each documented opcode. Generated code also runs 2,976
unofficial instruction cases offline or 930,000 additional cases with the full
corpus. The optional NesHawk probe exercises a UxROM return after a bank change.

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
requires SDL2 (`libSDL2-2.0.so.0`). Use the arrows to move, Z for A, X for B,
either Enter key for Start and M or either Shift for Select. Space pauses, F10 toggles
sound and Esc exits.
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

## Split a Camerica collection into individual cartridges

Use `nes-recompile IMAGE OUT --split-camerica GROUP[@RESET] ...` with
a verified classic mapper 104 or legacy mapper 71 collection. Each game
must occupy one independent 256 KiB PRG group and use CHR RAM. Trace
the menu's bank writes and the first instruction after each selection.
List the zero-based decimal groups in menu order. For example, `1 0`
extracts the second group to `01.nes` and the first to `02.nes`.

Each output has a new mapper 71 header and the original mirroring bit.
If a group's reset starts the menu, append `@` and the four hexadecimal
digits of the observed direct entry in the fixed bank. This changes
only the two reset vector bytes in that copy. Verify every output from
cold boot against the menu selection, including input. Games that need
shared banks or setup performed by the menu need separate analysis.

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

Use the same frame and button syntax as `--record`. MMC1, UxROM, MMC3 and AxROM default to 120 boot
frames. NROM and CNROM default to static discovery. Pass `--static` to skip execution.
Static output has no replay frames or data read evidence. On banked PRG it labels
the power-on vectors and keeps other candidates in the fallback files.

Use `--trace` for NROM games with indirect jumps or data directly after a
branch. The compiler prepares candidates at each CPU address backed by PRG,
including mirrored entries. Only executed candidates become observed code.
A JAM instruction on the live path stops the trace. Keep the
unresolved files so paths outside the recording can run.

Read `map.txt` first. When a trace matches a supported decision, follow
`Gameplay/README.txt` to the observed inputs, conditions and effects.
`Gameplay/Decisions.cs` explains the trace. To make an edit, copy the entire
`Gameplay/` folder to a fresh sibling and change `Rule.cs` there. Build
`ContextMod.csproj` and use the generated image profile with the mod loader.
The game still executes the timed instructions under `Recompiled/`.

When the trace includes a paired position update and sprite uploads,
start in `Gameplay/Decisions.cs`. Read the observed slots, P1 probes, proposed
positions and drawing examples together. In `Gameplay/Views.cs`, a slot reads
the current position at the write. The horizontal rule receives both proposed
coordinates. Return `proposedX` to preserve the game’s choice or the slot’s
current X to suppress that horizontal change. A step the game already rejected
does not reach the hook. See [the evidence guide](resources.howto/howto.readable-output.txt)
for `movement.tsv`, `drawing.tsv` and the limits of these inferences.

To carry confirmed names forward, copy `names.json` to a private location,
change its values and pass `--names FILE` before `--trace` for the same image.
The generator updates declarations and references together. Your separate
mod remains yours to review and port. Use `gameplay-input.txt` with
`--record` for a matched replay.

For other paths, find a button response in `input.tsv` or an indexed loop
in `objects.tsv`. Look up the effective RAM address in `fields.tsv`, follow
the writer offset to `instructions.tsv` and open its Source file and line. After
edits move those lines, match Method to File in
`routines.tsv`. `editing.txt` explains the evidence and debugging commands.

For an interactive trace use `--play --input-log pads.txt` in a generated game.
Pass `--input pads.txt` after `--trace FRAMES` or `--record DIR FRAMES`.
The log records both controllers. Choose a frame count covering the input.
When the game reads P1, the compiler replays the script with each additional
button held through the final 60 frames. Use `--trace FRAMES --probe-frame N`
to start these experiments at a particular moment. These runs cost extra time.
A button response may include downstream changes and screen copies.

From a traced project, substitute observed addresses and your own inputs.

```sh
dotnet build Game.csproj -c Release
dotnet bin/Release/net10.0/Game.dll rom.nes --record watch 200 --frames 120-125 --watch-write 0311
dotnet bin/Release/net10.0/Game.dll rom.nes --record stop 200 --break 00049 --ram 0300-0311
dotnet run -c Release --project Facts -- rom.nes
```

The facts project reruns the original trace inputs. A changed check prints
its label and returns exit code 1. Append the directory containing approved
mods to include them. See `editing.txt` for replay checkpoints and limitations.

Open `Recompiled/Reset.cs` and `Recompiled/Interrupts.cs` for console entries.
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

Each mod lives in a separate project. Copy the skill's
[`command.release.sh`](skills/nes-recompiler/templates/command.release.sh)
into that project beside its matching `.csproj` and `.json` files.
`bash command.release.sh package` builds a DLL and profile ZIP.
The mod's `release` command installs and approves only that mod using
its own `command.release.settings`. The game's release stays independent.

Normal launch loads all approved mods for the image. Move a mod's DLL
and JSON between `mods/` and `mods-disabled/` and restart to toggle it.
Use `play-no-mods.bat` or `play-no-mods.sh` for one clean session without
gameplay DLLs. Older builds can pass `--no-mods` to the regular launcher.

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

Execution from RAM, unimplemented expansion devices and other mapper families
can still stop a game. Static discovery can reach embedded data. Try `--trace`
to follow the live path. The unstable immediate opcodes use the vector corpus
model with $EE. Physical CPUs can differ. DMC sample reads use live cartridge
mapping and stall the CPU. Exact DMA collisions, controller glitches and sound
quality still need hardware comparison. The PPU approximates sprite evaluation,
fetch timing and register races. A successful boot cannot establish that every
level, board revision or input sequence works.

See [starting.point.txt](starting.point.txt) for the architecture and
[the research report](resources.howto/recommendation.nes-recompiler.txt) for timing,
sources and estimates. Keep local cartridges under `resources.games.nes/`.
