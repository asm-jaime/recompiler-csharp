using NesRecompiler.Decoding;
using Recompiler.Core;

namespace NesRecompiler;

public sealed class NesEffects
{
    public EffectGraph Lift(IEnumerable<Instruction> instructions) => new(instructions.Select(Effect));

    private InstructionEffect Effect(Instruction instruction)
    {
        var mapped = new List<int> { instruction.ProgramOffset };
        if (instruction.OperandOffset is { } low)
        {
            mapped.Add(low);
        }
        if (instruction.HighOffset is { } high)
        {
            mapped.Add(high);
        }
        var site = new InstructionEffect(instruction.Address, instruction.NextAddress, mapped, EffectKind.Opaque);
        var target = unchecked((ushort)(instruction.NextAddress + (sbyte)instruction.Operand));
        var field = instruction.Mode switch
        {
            AddressMode.ZeroPage or AddressMode.Absolute when instruction.Operand < 2048 =>
                new MemoryField(null, instruction.Operand, null, 0, 8, ByteOrder.LittleEndian, 1),
            AddressMode.AbsoluteX when instruction.Operand < 0x701 =>
                new MemoryField(null, instruction.Operand, "X", 8, 8, ByteOrder.LittleEndian, 1),
            _ => null
        };
        if (field != null)
        {
            var last = field.Offset + (field.Index switch { null => 0, _ => byte.MaxValue });
            field = field with { MayAliasStack = field.Offset < 0x200 && last >= 0x100 };
        }
        return instruction.Operation switch
        {
            Operation.PushAccumulator => site with { Kind = EffectKind.Push, Register = "A", RegisterBits = 8 },
            Operation.PullAccumulator => site with { Kind = EffectKind.Pop, Register = "A", RegisterBits = 8 },
            Operation.JumpAbsolute => site with { Kind = EffectKind.Jump, Target = instruction.Operand },
            Operation.JumpToSubroutine => site with { Kind = EffectKind.Call, Target = instruction.Operand },
            Operation.ReturnFromSubroutine => site with { Kind = EffectKind.Return },
            Operation.BranchIfEqual => site with { Kind = EffectKind.BranchIfZero, Target = target },
            Operation.BranchIfNotEqual => site with { Kind = EffectKind.BranchIfNotZero, Target = target },
            Operation.LoadAccumulatorImmediate => site with
            {
                Kind = EffectKind.Constant, Literal = instruction.Operand, Register = "A", RegisterBits = 8
            },
            Operation.LoadAccumulator or Operation.LoadAccumulatorAbsolute when field != null =>
                site with { Kind = EffectKind.TestZero, Field = field, Register = "A", RegisterBits = 8 },
            Operation.StoreAccumulator or Operation.StoreAccumulatorZeroPage or Operation.StoreAccumulatorAbsolute when field != null =>
                site with { Kind = EffectKind.Store, Field = field, Register = "A", RegisterBits = 8 },
            Operation.ClearCarry or Operation.SetCarry =>
                site with { Kind = EffectKind.PrepareCarry, Carry = instruction.Operation == Operation.SetCarry },
            Operation.AddWithCarry or Operation.SubtractWithCarry when instruction.Mode == AddressMode.Immediate =>
                site with
                {
                    Kind = EffectKind.ChangeRegister, Register = "A", RegisterBits = 8,
                    Carry = instruction.Operation == Operation.SubtractWithCarry,
                    Delta = instruction.Operation switch
                    {
                        Operation.AddWithCarry => instruction.Operand,
                        _ => -instruction.Operand
                    }
                },
            Operation.Increment when field != null => site with { Kind = EffectKind.Add, Field = field, Delta = 1 },
            Operation.Decrement when field != null => site with { Kind = EffectKind.Add, Field = field, Delta = -1 },
            _ => site
        };
    }
}
