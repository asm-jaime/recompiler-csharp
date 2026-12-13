using NesRecompiler.Decoding;
using NesRecompiler.Discovery;
using NesRecompiler.Runtime;
using NesRecompiler.Writing;

namespace NesRecompiler;

public sealed record Compilation(string Source, IReadOnlyList<Instruction> Instructions);

public sealed class NesPipeline
{
    public Compilation Compile(NromCartridge cartridge)
    {
        var instructions = new RoutineDiscovery().Discover(cartridge);
        var source = new ProgramWriter().Write(instructions, cartridge.ImageSha256);
        return new Compilation(source, instructions);
    }
}
