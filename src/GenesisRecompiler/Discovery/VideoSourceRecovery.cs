using GenesisRecompiler.Decoding;
using GenesisRecompiler.Discovery;
using Recompiler.Core;

namespace GenesisRecompiler;

public sealed record VideoSource(int? Pointer, uint Source, int Length, uint Call, uint Helper, uint Upload, int Destination, bool Palette);

public sealed class VideoSourceRecovery
{
    private readonly StaticOperands operands = new();

    public IEnumerable<VideoSource> Discover(RoutineMap map, byte[] rom)
    {
        var effects = new GenesisEffects().LiftResources(map);
        var code = map.Routines.SelectMany(routine => routine.Instructions).Distinct()
            .Where(site => effects.At(site.Address) != null).ToDictionary(site => site.Address);
        foreach (var routine in map.Routines)
        {
            foreach (var call in routine.Instructions)
            {
                if (effects.At(call.Address) is not { Kind: EffectKind.Call, Target: { } helper } ||
                    Transfer(code, helper) is not { } transfer)
                {
                    continue;
                }
                var flow = new DefinitionFlow(effects, routine.Entry, call.Address);
                var pointers = new PointerFlow(effects, flow, rom);
                foreach (var source in pointers.Before(call.Address, transfer.Register, 32))
                {
                    if (source.Address % 2 == 0 && source.Address + (long)transfer.Length <= Math.Min(rom.Length, 0x400000))
                    {
                        yield return new VideoSource(source.Entry, source.Address, transfer.Length, call.Address,
                            helper, transfer.Site, transfer.Destination, transfer.Palette);
                    }
                }
            }
        }
    }

    private sealed record Upload(string Register, uint Site, int Length, int Destination, bool Palette);

    private Upload? Transfer(Dictionary<uint, Instruction> code, uint helper)
    {
        if (code.GetValueOrDefault(helper) is not
            { Operation: Operation.Move, Size: OperandSize.Word, Source: { Mode: AddressingMode.Immediate, Value: 0x8F02 } } increment ||
            operands.Address(increment.Destination) != 0xC00004 ||
            code.GetValueOrDefault(increment.Next) is not
            { Operation: Operation.Move, Size: OperandSize.Long, Source: { Mode: AddressingMode.Immediate, Value: var command } } control ||
            operands.Address(control.Destination) != 0xC00004 || (command & 0xC00000F0) is not (0x40000000 or 0xC0000000) ||
            code.GetValueOrDefault(control.Next)?.Source is not { Mode: AddressingMode.PostIncrement, Register: < 7 } source)
        {
            return null;
        }
        var palette = (command >> 30) == 3;
        var destination = (int)(((command & 3) << 14) | ((command >> 16) & 0x3FFF));
        var next = control.Next;
        var length = 0;
        while (code.GetValueOrDefault(next) is { Operation: Operation.Move, Size: OperandSize.Word or OperandSize.Long } write &&
            write.Source == source && operands.Address(write.Destination) == 0xC00000)
        {
            length += write.Size switch { OperandSize.Word => 2, _ => 4 };
            next = write.Next;
        }
        var limit = palette switch { true => 128, false => 65536 };
        if (destination % 32 != 0 || length == 0 || length % 32 != 0 || destination + length > limit)
        {
            return null;
        }
        return new Upload($"A{source.Register}", control.Next, length, destination, palette);
    }
}
