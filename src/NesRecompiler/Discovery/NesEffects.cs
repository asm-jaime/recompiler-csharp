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
        if (instruction.Mode is AddressMode.ZeroPage or AddressMode.Absolute &&
            instruction.Operation is Operation.LoadAccumulator or Operation.LoadAccumulatorAbsolute or Operation.CompareAccumulator)
        {
            site = site with { Sample = new SampleRead(instruction.Operand, 8, "A", instruction.Operation == Operation.CompareAccumulator) };
        }
        if (instruction is { Operation: Operation.And, Mode: AddressMode.Immediate } &&
            System.Numerics.BitOperations.IsPow2((uint)instruction.Operand))
        {
            site = site with { Check = new BitCheck("A", System.Numerics.BitOperations.Log2((uint)instruction.Operand)) };
        }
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
        var effect = instruction.Operation switch
        {
            Operation.PushAccumulator => site with { Kind = EffectKind.Push, Register = "A", RegisterBits = 8 },
            Operation.PullAccumulator => site with { Kind = EffectKind.Pop, Register = "A", RegisterBits = 8 },
            Operation.JumpAbsolute => site with { Kind = EffectKind.Jump, Target = instruction.Operand },
            Operation.JumpToSubroutine => site with { Kind = EffectKind.Call, Target = instruction.Operand },
            Operation.ReturnFromSubroutine => site with { Kind = EffectKind.Return },
            Operation.BranchIfEqual => site with { Kind = EffectKind.BranchIfZero, Target = target },
            Operation.BranchIfNotEqual => site with { Kind = EffectKind.BranchIfNotZero, Target = target },
            Operation.IncrementX or Operation.DecrementX or Operation.IncrementY or Operation.DecrementY =>
                site with
                {
                    Kind = EffectKind.ChangeRegister, RegisterBits = 8,
                    Register = instruction.Operation switch
                    {
                        Operation.IncrementX or Operation.DecrementX => "X",
                        _ => "Y"
                    },
                    Delta = instruction.Operation switch
                    {
                        Operation.IncrementX or Operation.IncrementY => 1,
                        _ => -1
                    }
                },
            Operation.LoadXImmediate => site with
            {
                Kind = EffectKind.Constant, Literal = instruction.Operand, Register = "X", RegisterBits = 8
            },
            Operation.LoadY when instruction.Mode == AddressMode.Immediate => site with
            {
                Kind = EffectKind.Constant, Literal = instruction.Operand, Register = "Y", RegisterBits = 8
            },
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
        const ConditionFlag result = ConditionFlag.Zero | ConditionFlag.Negative;
        return effect with
        {
            ReadsFlags = effect.Kind switch
            {
                EffectKind.BranchIfZero or EffectKind.BranchIfNotZero => ConditionFlag.Zero,
                EffectKind.ChangeRegister when effect.Carry.HasValue => ConditionFlag.Carry,
                _ => ConditionFlag.None
            },
            WritesFlags = effect.Kind switch
            {
                EffectKind.Constant or EffectKind.TestZero or EffectKind.Pop or EffectKind.Add => result,
                EffectKind.ChangeRegister when !effect.Carry.HasValue => result,
                EffectKind.ChangeRegister => result | ConditionFlag.Carry | ConditionFlag.Overflow,
                EffectKind.PrepareCarry => ConditionFlag.Carry,
                _ => ConditionFlag.None
            }
        };
    }
}
