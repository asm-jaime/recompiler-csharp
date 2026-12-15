using GenesisRecompiler.Decoding;
using GenesisRecompiler.Discovery;
using Recompiler.Core;

namespace GenesisRecompiler;

public sealed class GenesisEffects
{
    public EffectGraph Lift(RoutineMap map) =>
        new(map.Routines.SelectMany(routine => routine.Instructions).Distinct().Select(Effect));

    private InstructionEffect Effect(Instruction instruction)
    {
        var mapped = Enumerable.Range((int)instruction.Address, instruction.Length).ToArray();
        var site = new InstructionEffect(instruction.Address, instruction.Next, mapped, EffectKind.Opaque);
        var field = Field(instruction.Destination, instruction.Size);
        return instruction.Operation switch
        {
            Operation.BranchToSubroutine => site with { Kind = EffectKind.Call, Target = instruction.Target },
            Operation.Return => site with { Kind = EffectKind.Return },
            Operation.Branch when instruction.Condition == Condition.Equal =>
                site with { Kind = EffectKind.BranchIfZero, Target = instruction.Target },
            Operation.Branch when instruction.Condition == Condition.NotEqual =>
                site with { Kind = EffectKind.BranchIfNotZero, Target = instruction.Target },
            Operation.Test when field != null => site with { Kind = EffectKind.TestZero, Field = field },
            Operation.AddQuick when field != null =>
                site with { Kind = EffectKind.Add, Field = field, Delta = (int)instruction.Source!.Value },
            Operation.SubtractQuick when field != null =>
                site with { Kind = EffectKind.Add, Field = field, Delta = -(int)instruction.Source!.Value },
            _ => site
        };
    }

    private MemoryField? Field(Operand? operand, OperandSize size)
    {
        var bits = size switch { OperandSize.Byte => 8, OperandSize.Word => 16, OperandSize.Long => 32, _ => 0 };
        var alignment = bits switch { 8 => 1, _ => 2 };
        if (bits == 0)
        {
            return null;
        }
        if (operand is { Mode: AddressingMode.Indexed, IndexRegister: < 8 })
        {
            var indexBits = operand.LongIndex switch { true => 32, false => 16 };
            return new MemoryField($"A{operand.Register}", operand.Displacement, $"D{operand.IndexRegister}",
                indexBits, bits, ByteOrder.BigEndian, alignment);
        }
        if (operand is { Mode: AddressingMode.AbsoluteShort or AddressingMode.AbsoluteLong } &&
            (operand.Value & 0xFFFFFF) >= 0xFF0000 && operand.Value % alignment == 0)
        {
            return new MemoryField(null, (int)(operand.Value & 0xFFFFFF), null, 0, bits, ByteOrder.BigEndian, alignment);
        }
        return null;
    }
}
