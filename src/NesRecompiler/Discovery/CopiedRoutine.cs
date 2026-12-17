using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler.Discovery;

public interface ICopiedCodeTrace
{
    CopiedRoutine? StepCopy(RecompiledMachine machine);
}

public sealed record OperandPatch(Instruction Original, ushort Replacement);

public sealed class CopiedRoutine(ushort start, string region, ReadOnlyMemory<byte> bytes,
    IReadOnlyDictionary<ushort, Instruction> instructions, IReadOnlyList<OperandPatch>? patches = null,
    ushort[]? videoLoads = null)
{
    public ushort Start { get; } = start;
    public string Region { get; } = region;
    public ReadOnlyMemory<byte> Bytes { get; } = bytes;
    public IReadOnlyDictionary<ushort, Instruction> Instructions { get; } = instructions;
    public IReadOnlyList<OperandPatch> Patches { get; } = patches ?? [];
    public ReadOnlyMemory<ushort> VideoLoads { get; } = videoLoads ?? [];
    public bool IsVideoTransfer { get; } = videoLoads is not null;
    public bool IsFourByteRoutine { get; } = region is "RAM" or "WRAM" && bytes.Length == 4;
    public bool IsCalledReturn { get; } = region == "RAM" && bytes.Span is [0x60];
    internal bool IsInlineCall { get; } = region == "RAM" && bytes.Length == 6 && videoLoads is null;
    public string Variant { get; } = patches switch
    {
        _ when videoLoads is { Length: 0 } => "_Video_Fixed_" + Convert.ToHexString(SHA256.HashData(bytes.Span)),
        _ when videoLoads is { Length: > 0 } &&
            patches?.LastOrDefault(item => item.Original.Operation == Operation.JumpAbsolute) is { } jump
            => $"_Video_Jump_{jump.Replacement:X4}",
        _ when videoLoads is { Length: > 0 } => "_Video",
        _ when region is "RAM" or "WRAM" && bytes.Length is 1 or 4 or 6 => "_Written_" + Convert.ToHexString(bytes.Span),
        _ when region == "RAM" && bytes.Span[0] == 0xB9 => "_Indexed_" + Convert.ToHexString(SHA256.HashData(bytes.Span)),
        _ when region == "WRAM" => $"_Reader_{bytes.Span[1]:X2}",
        { Count: > 0 } => "_Patch_" + Convert.ToHexString(SHA256.HashData(bytes.Span)),
        _ => ""
    };
    private IReadOnlyDictionary<ushort, string>? names;
    public IReadOnlyDictionary<ushort, string> Names => names ??= Instructions.ToDictionary(item => item.Key,
        item => $"RAM_{item.Key:X4}_Match_{Region}_{item.Value.ProgramOffset:X5}{Variant}");
}

public sealed partial class CopyDiscovery(NromCartridge cartridge)
{
    private readonly Dictionary<ushort, List<CopiedRoutine>> routines = [];
    private readonly InstructionDecoder decoder = new(cartridge);
    private readonly ConditionalWeakTable<RecompiledMachine, RamWriteHistory> histories = new();
    private RecompiledMachine? observed;

    public void ObserveWrites(RecompiledMachine machine)
    {
        if (observed != machine)
        {
            histories.GetValue(machine, cpu => new RamWriteHistory(cpu));
            observed = machine;
        }
    }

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
        var copy = Identify(machine);
        if (copy is { Region: "PRG" or "CHR" } && copy.Start == machine.ProgramCounter && histories.TryGetValue(machine, out var history))
        {
            history.Remember(copy, machine);
        }
        return copy;
    }

    private CopiedRoutine? Identify(RecompiledMachine machine)
    {
        var pc = machine.ProgramCounter;
        if (routines.TryGetValue(pc, out var known))
        {
            foreach (var routine in known)
            {
                if (routine.IsVideoTransfer)
                {
                    if (machine.MatchesVideoTransfer(routine.Start, routine.Bytes.Span, routine.VideoLoads.Span))
                    {
                        return routine;
                    }
                }
                else if (machine.MatchesCopy(routine.Start, routine.Bytes.Span) &&
                    (!routine.IsCalledReturn || machine.MatchesCalledReturn()) &&
                    (routine.Region is not ("RAM" or "WRAM") || routine.Bytes.Length == 3 ||
                        WasWritten(machine, routine.Start, routine.Bytes.Span)))
                {
                    return routine;
                }
            }
        }

        var copy = pc switch
        {
            >= 0x6000 and < 0x8000 when known is null ||
                known.Any(entry => entry.Start == pc && entry.VideoLoads.IsEmpty) => CartridgeRoutine(machine, pc),
            < 0x2000 when known is null => InternalCopy(machine, pc) ?? InternalVideoTransfer(machine, pc),
            < 0x2000 when !known.Any(entry => entry.Region == "RAM") => InternalCopy(machine, pc),
            _ => null
        };
        if (copy is null && pc < 0x2000 && (known is null || known.Any(entry => entry.Start == pc)))
        {
            copy = IndexedTransfer(machine, pc);
        }
        copy ??= WrittenRoutine(machine, pc);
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

    private bool WasWritten(RecompiledMachine machine, ushort start, ReadOnlySpan<byte> bytes) =>
        histories.TryGetValue(machine, out var history) && history.WasWritten(start, bytes);

    private CopiedRoutine? IndexedTransfer(RecompiledMachine machine, ushort start)
    {
        var ram = machine.InternalRamFrom(start);
        var end = 0;
        var destination = 0;
        while (ram[end..] is [0xB9, _, >= 0x80, 0x9D, var low, var high, ..])
        {
            var target = low | high << 8;
            if (target > 0x1F00 || end > 0 && target != destination + 1)
            {
                return null;
            }
            destination = target;
            end += 6;
        }
        if (end < 6 || ram[end..] is not [0x60, ..])
        {
            return null;
        }
        var first = destination - end / 6 + 1;
        for (var index = 0; index <= end; index++)
        {
            if (((start + index - first) & 0x7FF) <= destination + byte.MaxValue - first)
            {
                return null;
            }
        }
        var bytes = ram[..(end + 1)];
        if (!WasWritten(machine, start, bytes))
        {
            return null;
        }
        return DecodeRoutine(start, "RAM", bytes, null);
    }

    private CopiedRoutine? WrittenRoutine(RecompiledMachine machine, ushort start)
    {
        var ram = machine.ExecutableRamFrom(start);
        if (ram is [0x60, ..] && start < 0x2000)
        {
            if (machine.MatchesCalledReturn() && WasWritten(machine, start, ram[..1]))
            {
                return DecodeWithReturn(start, "RAM", ram[..1]);
            }
            if (start >= 3 && routines.TryGetValue((ushort)(start - 3), out var calls))
            {
                foreach (var call in calls)
                {
                    if (call.IsInlineCall && call.Start + 3 == start &&
                        machine.MatchesCopy(call.Start, call.Bytes.Span) && WasWritten(machine, call.Start, call.Bytes.Span))
                    {
                        return DecodeWithReturn(call.Start, "RAM", call.Bytes.Span[..4]);
                    }
                }
            }
        }
        if (start < 0x2000 && ram is [0x20, _, >= 0x80, _, < 0x20 or >= 0x80, 0x60, ..] &&
            WasWritten(machine, start, ram[..6]))
        {
            return DecodeWithReturn(start, "RAM", ram[..6]);
        }
        if (ram is not [var opcode, var low, var high, 0x60, ..])
        {
            return null;
        }
        var operand = low | high << 8;
        var allowed = opcode switch
        {
            0x20 => operand >= 0x8000,
            0xAD => operand is < 0x2000 or >= 0x8000,
            0xBD => operand is <= 0x1F00 or >= 0x8000,
            0x8D or 0xEE => operand < 0x2000 && (start >= 0x6000 ||
                (operand & 0x7FF) - (start & 0x7FF) is < 0 or >= 4),
            _ => false
        };
        if (!allowed || !WasWritten(machine, start, ram[..4]))
        {
            return null;
        }
        var region = start switch { < 0x2000 => "RAM", _ => "WRAM" };
        return DecodeWithReturn(start, region, ram[..4]);
    }

    private CopiedRoutine? CartridgeRoutine(RecompiledMachine machine, ushort pc)
    {
        var ram = machine.ExecutableRamFrom(pc);
        if (ram is not [0xB1, _, 0x60, ..])
        {
            return CartridgeTransfer(machine, pc);
        }
        return DecodeWithReturn(pc, "WRAM", ram[..3]);
    }

    private CopiedRoutine DecodeWithReturn(ushort pc, string region, ReadOnlySpan<byte> routine)
    {
        var bytes = routine.ToArray();
        var offset = bytes.Length - 1;
        var exit = (ushort)(pc + offset);
        var instructions = new Dictionary<ushort, Instruction>
        {
            [pc] = decoder.DecodeCopy(pc, 0, bytes)!,
            [exit] = decoder.DecodeCopy(exit, offset, bytes)!
        };
        return new CopiedRoutine(pc, region, bytes, instructions);
    }

    private CopiedRoutine? InternalCopy(RecompiledMachine machine, ushort pc)
    {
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
        var copy = Match(pc, ram, ram[..prefix], "PRG", cartridge.ProgramRom) ??
            Match(pc, ram, ram[..prefix], "CHR", cartridge.CharacterRom);
        if (copy is null && prefix == 5 && histories.TryGetValue(machine, out var history))
        {
            copy = MatchPatched(pc, ram, prefix, history);
        }
        if (copy is { Patches.Count: > 0 })
        {
            return VideoTransfer(copy);
        }
        return copy;
    }

    private CopiedRoutine? MatchPatched(ushort start, ReadOnlySpan<byte> ram, int prefix, RamWriteHistory history)
    {
        if (history.LastEntry(start) is { } prior)
        {
            var source = prior.Region switch
            {
                "PRG" => cartridge.ProgramRom,
                _ => cartridge.CharacterRom
            };
            var offset = prior.Instructions[start].ProgramOffset;
            var original = source.Span.Slice(offset, prior.Bytes.Length);
            if (history.Revise(prior, original, ram[..original.Length]) is { } revised)
            {
                return revised;
            }
        }
        foreach (var original in history.Prefixes(start, prefix))
        {
            var copy = Match(start, ram, original, "PRG", cartridge.ProgramRom, history) ??
                Match(start, ram, original, "CHR", cartridge.CharacterRom, history);
            if (copy is not null)
            {
                return copy;
            }
        }
        return null;
    }

    private CopiedRoutine? Match(ushort start, ReadOnlySpan<byte> ram, ReadOnlySpan<byte> prefix, string region,
        ReadOnlyMemory<byte> source, RamWriteHistory? history = null)
    {
        var search = 0;
        while (source.Span[search..].IndexOf(prefix) is >= 0 and var match)
        {
            var offset = search + match;
            var body = new Dictionary<ushort, Instruction>();
            var candidate = ram;
            if (history is not null)
            {
                candidate = source.Span.Slice(offset, Math.Min(ram.Length, source.Length - offset));
            }
            var length = Recover(start, candidate, source, offset, body);
            if (length >= prefix.Length)
            {
                if (history is null)
                {
                    return new CopiedRoutine(start, region, source.Slice(offset, length), body);
                }
                if (history.Patched(start, region, candidate[..length], ram[..length], body) is { } patched)
                {
                    return patched;
                }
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
                code.Operation == Operation.JumpIndirect && code.Operand is >= 0x2000 and < 0x8000 ||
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
