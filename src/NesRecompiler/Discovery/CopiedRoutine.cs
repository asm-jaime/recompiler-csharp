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
        var pending = new Stack<int>();
        pending.Push(0);
        var destinations = new SortedSet<int>();
        var occupied = new bool[ram.Length];
        var length = 0;
        while (pending.Count > 0 || destinations.Count > 0 && destinations.Min < length)
        {
            if (!pending.TryPop(out var position))
            {
                position = destinations.Min;
                destinations.Remove(position);
            }
            if (position < 0 || position >= ram.Length || position >= source.Length - offset)
            {
                return 0;
            }
            var pc = (ushort)(start + position);
            if (body.ContainsKey(pc))
            {
                continue;
            }
            if (decoder.DecodeCopy(pc, offset + position, source) is not { } code ||
                code.Operation == Operation.Break ||
                code.Operation == Operation.JumpIndirect && code.Operand < 0x8000 ||
                code.Operation is Operation.JumpToSubroutine or Operation.JumpAbsolute && code.Operand is >= 0x2000 and < 0x8000)
            {
                return 0;
            }
            var next = code.NextAddress - start;
            if (next > ram.Length)
            {
                return 0;
            }
            for (var index = position; index < next; index++)
            {
                if (occupied[index] || ram[index] != source.Span[offset + index])
                {
                    return 0;
                }
                occupied[index] = true;
            }
            body.Add(pc, code);
            length = Math.Max(length, next);
            if (code.Mode == AddressMode.Relative)
            {
                pending.Push(next + (sbyte)code.Operand);
            }
            if (code.Operation is Operation.JumpToSubroutine or Operation.JumpAbsolute &&
                code.Operand >= start && code.Operand < start + ram.Length)
            {
                destinations.Add(code.Operand - start);
            }
            if (code.Operation is not (Operation.ReturnFromSubroutine or Operation.ReturnFromInterrupt or Operation.JumpAbsolute or Operation.JumpIndirect))
            {
                pending.Push(next);
            }
        }
        if (!ram[..length].SequenceEqual(source.Span.Slice(offset, length)))
        {
            return 0;
        }
        return length;
    }
}
