using NesRecompiler.Decoding;
using NesRecompiler.Discovery;
using NesRecompiler.Runtime;
using NesRecompiler.Writing;

namespace NesRecompiler;

public sealed record Compilation(string Source, IReadOnlyList<Instruction> Instructions);

public sealed class NesPipeline
{
    public bool UsesNtsc(ReadOnlySpan<byte> image, CartridgeLayout? layout)
    {
        if (layout?.Timing is int timing)
        {
            return timing is 0 or 2;
        }
        return image.Length >= 16 && image.StartsWith("NES\x1A"u8) &&
            (image[7] & 12) == 8 && (image[12] & 3) is 0 or 2;
    }

    public string CompileFullGame(NromCartridge cartridge) => new FullProgramWriter(cartridge).Write(cartridge);

    public Compilation CompileGame(NromCartridge cartridge, IEnumerable<ushort>? additionalEntries = null, bool forTrace = false)
    {
        if (forTrace && !cartridge.HasBankedProgram)
        {
            var candidates = new InstructionDecoder(cartridge).DecodeNromCandidates();
            return new Compilation(new ProgramWriter().Write(candidates, cartridge.ImageSha256), candidates);
        }
        var entries = new List<ushort>();
        if (cartridge.NmiVector >= 0x8000)
        {
            entries.Add(cartridge.NmiVector);
        }
        if (cartridge.IrqVector >= 0x8000)
        {
            entries.Add(cartridge.IrqVector);
        }
        if (additionalEntries is not null)
        {
            entries.AddRange(additionalEntries);
        }
        return CompileEntries(cartridge, entries);
    }

    public Compilation Compile(NromCartridge cartridge) => CompileEntries(cartridge, []);

    private Compilation CompileEntries(NromCartridge cartridge, IEnumerable<ushort> entries)
    {
        if (cartridge.HasBankedProgram)
        {
            var candidates = new InstructionDecoder(cartridge).DecodeBanks();
            var program = new ProgramWriter().Write(candidates, cartridge.ImageSha256, true);
            return new Compilation(program, candidates);
        }
        var instructions = new RoutineDiscovery().Discover(cartridge, entries);
        var source = new ProgramWriter().Write(instructions, cartridge.ImageSha256);
        return new Compilation(source, instructions);
    }
}
