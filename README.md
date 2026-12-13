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

The compiler handles all 151 documented NES 6502 opcodes on NROM. Discovery
starts at reset, follows both branch paths, and queues subroutines and continuations.
Returns use the live CPU stack. Indirect transfers can only resume at compiled entries.
Unimplemented device accesses and undocumented opcodes stop with a diagnostic.
Dispatch checks the image SHA-256 and each instruction byte's mapping. The runtime
checks actual fetches against the generated code.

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
Battery-backed NROM game saves go under the local application data directory
in `NesRecompiler/saves`, keyed by the image digest.

Omit `--play` for a one-frame smoke test or use
`--record directory frames [frame=buttons ...]` for headless replay.
The [comparator](resources.howto/howto.comparator.txt) checks the generated project
against NesHawk with the same input script.

The first playtest targets fixed-bank NROM with code in PRG. Bank switching,
code in RAM, undocumented instructions and DMC sample playback are unsupported.
The PPU approximates sprite evaluation and register races. The mixer supplies
pulse, triangle and noise audio. Sound and video timing still need testing on
more cartridges.

See [starting.point.txt](starting.point.txt) for the architecture and
[the research report](resources.howto/recommendation.nes-recompiler.txt) for timing,
sources and estimates. Keep local cartridges under `resources.roms/`.
