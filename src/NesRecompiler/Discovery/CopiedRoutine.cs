using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler.Discovery;

public interface ICopiedCodeTrace
{
    CopiedRoutine? StepCopy(RecompiledMachine machine);
}

public sealed class CopiedRoutine(ushort start, string region, ReadOnlyMemory<byte> bytes, IReadOnlyDictionary<ushort, Instruction> instructions)
{
    public ushort Start { get; } = start;
    public string Region { get; } = region;
    public ReadOnlyMemory<byte> Bytes { get; } = bytes;
    public IReadOnlyDictionary<ushort, Instruction> Instructions { get; } = instructions;
    public IReadOnlyDictionary<ushort, string> Names { get; } = instructions.ToDictionary(item => item.Key,
        item => $"RAM_{item.Key:X4}_Match_{region}_{item.Value.ProgramOffset:X5}");
}

public sealed class CopyDiscovery(NromCartridge cartridge)
{
    private readonly Dictionary<ushort, List<CopiedRoutine>> routines = [];
    private readonly InstructionDecoder decoder = new(cartridge);

    public IEnumerable<Instruction> CharacterOperations()
    {
        var source = cartridge.CharacterRom;
        var seen = new bool[256];
        for (var offset = 0; offset < source.Length; offset++)
        {
            var opcode = source.Span[offset];
            if (!seen[opcode])
            {
                seen[opcode] = true;
                if (decoder.DecodeCopy(0, offset, source) is { } operation)
                {
                    yield return operation;
                }
            }
        }
    }

    public CopiedRoutine? Find(RecompiledMachine machine)
    {
        var pc = machine.ProgramCounter;
        if (routines.TryGetValue(pc, out var known))
        {
            foreach (var routine in known)
            {
                if (machine.MatchesCopy(routine.Start, routine.Bytes.Span))
                {
                    return routine;
                }
            }
        }

        var ram = machine.InternalRamFrom(pc);
        if (ram.Length < 3 || ram[0] is 0x00 or 0x6C or 0x60 or 0x40)
        {
            return null;
        }
        var prefix = 5;
        if (ram[0] == 0x4C)
        {
            if ((ram[1] | ram[2] << 8) != pc)
            {
                return null;
            }
            prefix = 3;
        }
        if (ram.Length < prefix || ram is [0x8D, _, _, 0x60, ..])
        {
            return null;
        }
        var copy = Match(pc, ram, prefix, "PRG", cartridge.ProgramRom) ??
            Match(pc, ram, prefix, "CHR", cartridge.CharacterRom);
        if (copy is not null)
        {
            foreach (var address in copy.Instructions.Keys)
            {
                if (!routines.TryGetValue(address, out var entries))
                {
                    entries = [];
                    routines.Add(address, entries);
                }
                entries.Add(copy);
            }
        }
        return copy;
    }

    private CopiedRoutine? Match(ushort start, ReadOnlySpan<byte> ram, int prefix, string region, ReadOnlyMemory<byte> source)
    {
        var search = 0;
        while (source.Span[search..].IndexOf(ram[..prefix]) is >= 0 and var match)
        {
            var offset = search + match;
            var body = new Dictionary<ushort, Instruction>();
            var length = Recover(start, ram, source, offset, body);
            if (length >= prefix)
            {
                return new CopiedRoutine(start, region, source.Slice(offset, length), body);
            }
            search = offset + 1;
        }
        return null;
    }

    private int Recover(ushort start, ReadOnlySpan<byte> ram, ReadOnlyMemory<byte> source, int offset,
        Dictionary<ushort, Instruction> body)
    {
        var targets = new List<int>();
        var length = 0;
        while (length < ram.Length && offset + length < source.Length)
        {
            var pc = (ushort)(start + length);
            if (decoder.DecodeCopy(pc, offset + length, source) is not { } code)
            {
                return 0;
            }
            var size = code.NextAddress - pc;
            if (length + size > ram.Length || !ram.Slice(length, size).SequenceEqual(source.Span.Slice(offset + length, size)))
            {
                return 0;
            }
            body.Add(pc, code);
            length += size;
            if (code.Mode == AddressMode.Relative)
            {
                targets.Add(start + length + (sbyte)code.Operand);
            }
            if (code.Operation == Operation.Break ||
                code.Operation == Operation.JumpIndirect && code.Operand < 0x8000 ||
                code.Operation == Operation.JumpToSubroutine && code.Operand < 0x8000 ||
                code.Operation == Operation.JumpAbsolute && code.Operand < 0x8000 && code.Operand != pc)
            {
                return 0;
            }
            if (code.Operation is Operation.ReturnFromSubroutine or Operation.ReturnFromInterrupt or Operation.JumpAbsolute or Operation.JumpIndirect)
            {
                if (targets.Any(target => !body.ContainsKey((ushort)target)))
                {
                    return 0;
                }
                return length;
            }
        }
        return 0;
    }
}
