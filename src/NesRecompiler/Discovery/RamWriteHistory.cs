using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler.Discovery;

internal sealed class RamWriteHistory
{
    private readonly record struct Write(long Cycle, byte Value);

    private readonly Write[] previous = new Write[2048];
    private readonly Write[] latest = new Write[2048];
    private readonly Dictionary<int, byte> cartridgeWrites = [];
    private readonly RecompiledMachine machine;
    private readonly Dictionary<ushort, (CopiedRoutine Routine, long Cycle, ReadOnlyMemory<byte> Bytes)> entries = [];

    public RamWriteHistory(RecompiledMachine machine)
    {
        this.machine = machine;
        machine.BusAccessed += Record;
    }

    public void Remember(CopiedRoutine routine, RecompiledMachine machine)
    {
        var bytes = routine.Bytes;
        if (!routine.VideoLoads.IsEmpty)
        {
            bytes = machine.InternalRamFrom(routine.Start)[..bytes.Length].ToArray();
        }
        entries[routine.Start] = (routine, machine.Cycles, bytes);
    }

    public CopiedRoutine? LastEntry(ushort start) => entries.GetValueOrDefault(start).Routine;

    private void Record(BusAccess access)
    {
        if (access is { Kind: BusAccessKind.Write, Address: >= 0x6000 and < 0x8000 })
        {
            var offset = machine.WritableProgramRamOffset(access.Address);
            if (offset >= 0)
            {
                cartridgeWrites[offset] = access.Value;
            }
        }
        if (access is { Kind: BusAccessKind.Write, Address: < 0x2000 })
        {
            var index = access.Address & 0x7FF;
            if (latest[index].Cycle == 0 || latest[index].Value != access.Value)
            {
                previous[index] = latest[index];
                latest[index] = new Write(access.Cycle, access.Value);
            }
        }
    }

    public bool WasWritten(ushort start, ReadOnlySpan<byte> bytes)
    {
        var offset = machine.WritableProgramRamOffset(start);
        for (var index = 0; index < bytes.Length; index++)
        {
            if (start < 0x2000)
            {
                var write = latest[(start & 0x7FF) + index];
                if (write.Cycle == 0 || write.Value != bytes[index])
                {
                    return false;
                }
            }
            else if (offset < 0 || !cartridgeWrites.TryGetValue(offset + index, out var value) || value != bytes[index])
            {
                return false;
            }
        }
        return true;
    }

    private Write Before(int index, long cycle)
    {
        if (latest[index].Cycle < cycle)
        {
            return latest[index];
        }
        return previous[index];
    }

    public IEnumerable<byte[]> Prefixes(ushort start, int length)
    {
        var first = start & 0x7FF;
        var times = new SortedSet<long> { long.MaxValue };
        for (var index = first; index < first + length; index++)
        {
            if (latest[index].Cycle == 0)
            {
                yield break;
            }
            if (previous[index].Cycle != 0)
            {
                times.Add(latest[index].Cycle);
            }
        }
        foreach (var cycle in times.Reverse())
        {
            var bytes = new byte[length];
            for (var index = 0; index < length; index++)
            {
                var write = Before(first + index, cycle);
                if (write.Cycle == 0 || write.Cycle >= cycle)
                {
                    yield break;
                }
                bytes[index] = write.Value;
            }
            yield return bytes;
        }
    }

    public CopiedRoutine? Revise(CopiedRoutine prior, ReadOnlySpan<byte> original, ReadOnlySpan<byte> ram)
    {
        var entry = entries[prior.Start];
        for (var index = 0; index < ram.Length; index++)
        {
            if (ram[index] != entry.Bytes.Span[index])
            {
                var write = latest[(prior.Start & 0x7FF) + index];
                if (write.Cycle <= entry.Cycle || write.Value != ram[index])
                {
                    return null;
                }
            }
        }
        var body = new Dictionary<ushort, Instruction>(prior.Instructions);
        foreach (var patch in prior.Patches)
        {
            var code = patch.Original;
            body[code.Address] = code;
        }
        return Apply(prior.Start, prior.Region, original, ram, body);
    }

    public CopiedRoutine? Patched(ushort start, string region, ReadOnlySpan<byte> original,
        ReadOnlySpan<byte> ram, Dictionary<ushort, Instruction> body)
    {
        if (!WasPresent(start, original, ram))
        {
            return null;
        }
        return Apply(start, region, original, ram, body);
    }

    private bool WasPresent(ushort start, ReadOnlySpan<byte> original, ReadOnlySpan<byte> ram)
    {
        var first = start & 0x7FF;
        var firstChange = long.MaxValue;
        for (var index = 0; index < ram.Length; index++)
        {
            var write = latest[first + index];
            if (write.Cycle == 0 || write.Value != ram[index])
            {
                return false;
            }
            if (original[index] != ram[index])
            {
                firstChange = Math.Min(firstChange, write.Cycle);
            }
        }
        if (firstChange == long.MaxValue)
        {
            return false;
        }
        for (var index = 0; index < ram.Length; index++)
        {
            var write = Before(first + index, firstChange);
            if (write.Cycle == 0 || write.Cycle >= firstChange || write.Value != original[index])
            {
                return false;
            }
        }

        return true;
    }

    private CopiedRoutine? Apply(ushort start, string region, ReadOnlySpan<byte> original,
        ReadOnlySpan<byte> ram, Dictionary<ushort, Instruction> body)
    {
        var expected = original.ToArray();
        var patches = new List<OperandPatch>();
        foreach (var code in body.Values.OrderBy(item => item.Address))
        {
            var position = code.Address - start;
            var size = code.NextAddress - code.Address;
            if (size == 1 || original.Slice(position, size).SequenceEqual(ram.Slice(position, size)))
            {
                continue;
            }
            ushort operand = ram[position + 1];
            if (size == 3)
            {
                operand |= (ushort)(ram[position + 2] << 8);
            }
            if (!Allowed(code, operand))
            {
                return null;
            }
            ram.Slice(position + 1, size - 1).CopyTo(expected.AsSpan(position + 1));
            patches.Add(new OperandPatch(code, operand));
        }
        if (!ram.SequenceEqual(expected))
        {
            return null;
        }
        foreach (var patch in patches)
        {
            body[patch.Original.Address] = patch.Original with { Operand = patch.Replacement };
        }
        return new CopiedRoutine(start, region, expected, body, patches);
    }

    private bool Allowed(Instruction code, ushort operand) => code.Opcode switch
    {
        0xA9 => true,
        0x20 when code.Operand == 0 => operand >= 0x8000,
        0xBD when code.Operand >= 0x8000 && operand >= 0x8000 => true,
        0xAD or 0xBD or 0xB9 => operand < 0x2000 && (code.Operand >> 8 == operand >> 8 ||
            code.Operand >= 0x8000 && (byte)operand == (byte)code.Operand),
        0x4C => operand >= 0x8000 && (code.Operand == code.NextAddress || code.Operand >= 0x8000),
        _ => false
    };
}
