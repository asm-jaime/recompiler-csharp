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

The compiler supports LDA immediate and absolute, LDX immediate, STA zero page
and absolute, JMP absolute, SEI, CLD, TXS, BPL, JSR and RTS on NROM. Discovery follows
both paths of BPL and emits each reachable instruction once, even in loops.
RTS resumes from the live CPU stack. Loads can read internal RAM and mapped PRG,
including mirrors. Stores can reach internal RAM and its mirrors.
Accesses to unimplemented devices stop with the target address.
Dispatch checks the image SHA-256 and each instruction byte's mapping. The runtime
checks actual fetches against the generated code. Unsupported instructions stop discovery.

The fast suite checks generated C# and an independent test-only CPU against
[10,000 vectors per opcode](fixtures/nes6502/source.txt) for SEI, STA absolute,
CLD, LDX immediate, LDA absolute, TXS, BPL, JSR and RTS. Separate tests drive IRQ at adjacent cycles
for each of these instructions. The optional NesHawk probe also exercises a UxROM return after
a bank change. UxROM support in the compiler is still pending.

Playable games, standalone project generation, graphics and
audio editing are future work.

See [starting.point.txt](starting.point.txt) for the architecture and
[the research report](resources.howto/recommendation.nes-recompiler.txt) for timing,
sources and estimates. Keep local cartridges under `resources.roms/`.
