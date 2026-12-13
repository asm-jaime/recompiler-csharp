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

Only LDA immediate, STA zero page and JMP absolute are implemented. Other opcodes and
mappers fail explicitly. Playable games, standalone project generation, graphics and
audio editing are future work.

See [starting.point.txt](starting.point.txt) for the architecture and
[the research report](resources.howto/recommendation.nes-recompiler.txt) for timing,
sources and estimates. Keep local cartridges under `resources.roms/`.
