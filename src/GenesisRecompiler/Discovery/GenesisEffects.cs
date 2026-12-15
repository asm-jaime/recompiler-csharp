using GenesisRecompiler.Decoding;
using GenesisRecompiler.Discovery;
using Recompiler.Core;

namespace GenesisRecompiler;

public sealed class GenesisEffects
{
    public EffectGraph Lift(RoutineMap map) =>
        new(map.Routines.SelectMany(routine => routine.Instructions).Distinct().Select(Effect));

    public EffectGraph LiftResources(RoutineMap map) =>
        new(map.Routines.SelectMany(routine => routine.Instructions).Distinct().Select(ResourceEffect));

    private InstructionEffect ResourceEffect(Instruction instruction)
    {
        var site = Effect(instruction);
        var address = new StaticOperands().Address(instruction.Source);
        if (instruction is { Operation: Operation.Move or Operation.Add, Source: { Mode: AddressingMode.DataRegister } input,
            Destination: { Mode: AddressingMode.DataRegister } output })
        {
            var kind = instruction.Operation switch { Operation.Move => EffectKind.Copy, _ => EffectKind.AddRegisters };
            return site with
            {
                Kind = kind, Register = $"D{output.Register}", RegisterBits = Bits(instruction.Size),
                InputRegister = $"D{input.Register}"
            };
        }
        if (instruction is { Operation: Operation.CompareImmediate, Destination.Mode: AddressingMode.DataRegister })
        {
            return site with { Kind = EffectKind.Compare };
        }
        if (instruction.Operation == Operation.Branch && site.Kind == EffectKind.Opaque)
        {
            return site with { Kind = EffectKind.ConditionalBranch, Target = instruction.Target };
        }
        if (instruction.Operation == Operation.JumpToSubroutine && address.HasValue)
        {
            return site with { Kind = EffectKind.Call, Target = address };
        }
        if (instruction is { Operation: Operation.LoadEffectiveAddress, Destination: { } pointer } && address.HasValue)
        {
            return site with { Kind = EffectKind.Constant, Literal = address, Register = $"A{pointer.Register}", RegisterBits = 32 };
        }
        if (instruction is { Operation: Operation.MoveAddress, Size: OperandSize.Long, Destination: { } target } &&
            Field(instruction.Source, instruction.Size) is { } field)
        {
            return site with { Kind = EffectKind.LoadPointer, Register = $"A{target.Register}", RegisterBits = 32, Field = field };
        }
        if (instruction is { Operation: Operation.AndImmediate or Operation.MoveQuick or Operation.LogicalShiftLeft,
            Source: { Mode: AddressingMode.Immediate } immediate, Destination: { Mode: AddressingMode.DataRegister } data })
        {
            var kind = instruction.Operation switch
            {
                Operation.MoveQuick => EffectKind.Constant,
                Operation.LogicalShiftLeft => EffectKind.ShiftLeft,
                _ => EffectKind.Mask
            };
            return site with { Kind = kind, Literal = immediate.Value, Register = $"D{data.Register}", RegisterBits = Bits(instruction.Size) };
        }
        return site;
    }

    private InstructionEffect Effect(Instruction instruction)
    {
        var effect = Decode(instruction);
        const ConditionFlag result = ConditionFlag.Zero | ConditionFlag.Negative | ConditionFlag.Carry | ConditionFlag.Overflow;
        return effect with
        {
            ReadsFlags = effect.Kind switch
            {
                EffectKind.BranchIfZero or EffectKind.BranchIfNotZero => ConditionFlag.Zero,
                _ => ConditionFlag.None
            },
            WritesFlags = effect.Kind switch
            {
                EffectKind.Constant when instruction.Operation == Operation.MoveAddress => ConditionFlag.None,
                EffectKind.TestZero or EffectKind.Constant or EffectKind.Store or EffectKind.Push or EffectKind.Pop => result,
                EffectKind.Add or EffectKind.ChangeRegister => result | ConditionFlag.Extend,
                _ => ConditionFlag.None
            }
        };
    }

    private InstructionEffect Decode(Instruction instruction)
    {
        var mapped = Enumerable.Range((int)instruction.Address, instruction.Length).ToArray();
        var site = new InstructionEffect(instruction.Address, instruction.Next, mapped, EffectKind.Opaque);
        if (instruction is { Operation: Operation.Move or Operation.Compare,
            Source: { Mode: AddressingMode.AbsoluteShort or AddressingMode.AbsoluteLong } sourceMemory,
            Destination: { Mode: AddressingMode.DataRegister } sample })
        {
            site = site with
            {
                Sample = new SampleRead(sourceMemory.Value & 0xFFFFFF, Bits(instruction.Size),
                    $"D{sample.Register}", instruction.Operation == Operation.Compare)
            };
        }
        if (instruction is { Operation: Operation.BitTest, Source: { Mode: AddressingMode.Immediate } bit,
            Destination: { Mode: AddressingMode.DataRegister } tested })
        {
            site = site with { Check = new BitCheck($"D{tested.Register}", (int)(bit.Value & 31)) };
        }
        var field = Field(instruction.Destination, instruction.Size);
        if (instruction is { Operation: Operation.MoveAddress, Size: OperandSize.Long,
            Source: { Mode: AddressingMode.Immediate } address, Destination: { Mode: AddressingMode.AddressRegister } pointer })
        {
            return site with
            {
                Kind = EffectKind.Constant, Literal = address.Value, Register = $"A{pointer.Register}", RegisterBits = 32
            };
        }
        if (instruction is { Operation: Operation.Move, Source: { Mode: AddressingMode.Immediate } immediate,
            Destination: { Mode: AddressingMode.DataRegister } target })
        {
            var literal = instruction.Size switch
            {
                OperandSize.Byte => immediate.Value & 0xFF,
                OperandSize.Word => immediate.Value & 0xFFFF,
                _ => immediate.Value
            };
            return site with
            {
                Kind = EffectKind.Constant, Literal = literal, Register = $"D{target.Register}",
                RegisterBits = Bits(instruction.Size)
            };
        }
        if (instruction.Operation == Operation.Move &&
            instruction.Destination is { Mode: AddressingMode.DataRegister } register &&
            Field(instruction.Source, instruction.Size) is { } loaded)
        {
            return site with
            {
                Kind = EffectKind.TestZero, Field = loaded, Register = $"D{register.Register}", RegisterBits = loaded.Bits
            };
        }
        if (instruction.Operation is Operation.AddQuick or Operation.SubtractQuick &&
            instruction.Destination is { Mode: AddressingMode.DataRegister } changed)
        {
            var amount = (int)instruction.Source!.Value;
            return site with
            {
                Kind = EffectKind.ChangeRegister, Register = $"D{changed.Register}", RegisterBits = Bits(instruction.Size),
                Delta = instruction.Operation switch { Operation.AddQuick => amount, _ => -amount }
            };
        }
        return instruction.Operation switch
        {
            Operation.Branch when instruction.Condition == Condition.True => site with { Kind = EffectKind.Jump, Target = instruction.Target },
            Operation.BranchToSubroutine => site with { Kind = EffectKind.Call, Target = instruction.Target },
            Operation.Return => site with { Kind = EffectKind.Return },
            Operation.Branch when instruction.Condition == Condition.Equal =>
                site with { Kind = EffectKind.BranchIfZero, Target = instruction.Target },
            Operation.Branch when instruction.Condition == Condition.NotEqual =>
                site with { Kind = EffectKind.BranchIfNotZero, Target = instruction.Target },
            Operation.Move when instruction.Source is { Mode: AddressingMode.DataRegister } saved &&
                instruction.Destination is { Mode: AddressingMode.PreDecrement, Register: 7 } =>
                site with { Kind = EffectKind.Push, Register = $"D{saved.Register}", RegisterBits = Bits(instruction.Size) },
            Operation.Move when instruction.Source is { Mode: AddressingMode.PostIncrement, Register: 7 } &&
                instruction.Destination is { Mode: AddressingMode.DataRegister } restored =>
                site with { Kind = EffectKind.Pop, Register = $"D{restored.Register}", RegisterBits = Bits(instruction.Size) },
            Operation.Move when field != null && instruction.Source is { Mode: AddressingMode.DataRegister } source =>
                site with { Kind = EffectKind.Store, Field = field, Register = $"D{source.Register}", RegisterBits = field.Bits },
            Operation.Test when field != null => site with { Kind = EffectKind.TestZero, Field = field },
            Operation.AddQuick when field != null =>
                site with { Kind = EffectKind.Add, Field = field, Delta = (int)instruction.Source!.Value },
            Operation.SubtractQuick when field != null =>
                site with { Kind = EffectKind.Add, Field = field, Delta = -(int)instruction.Source!.Value },
            _ => site
        };
    }

    private int Bits(OperandSize size) =>
        size switch { OperandSize.Byte => 8, OperandSize.Word => 16, OperandSize.Long => 32, _ => 0 };

    private MemoryField? Field(Operand? operand, OperandSize size)
    {
        var bits = Bits(size);
        var alignment = bits switch { 8 => 1, _ => 2 };
        if (bits == 0)
        {
            return null;
        }
        if (operand is { Mode: AddressingMode.Indexed, IndexRegister: < 8 })
        {
            var indexBits = operand.LongIndex switch { true => 32, false => 16 };
            return new MemoryField($"A{operand.Register}", operand.Displacement, $"D{operand.IndexRegister}",
                indexBits, bits, ByteOrder.BigEndian, alignment) { BaseBits = 32 };
        }
        if (operand is { Mode: AddressingMode.AbsoluteShort or AddressingMode.AbsoluteLong } &&
            (operand.Value & 0xFFFFFF) >= 0xFF0000 && operand.Value % alignment == 0)
        {
            return new MemoryField(null, (int)(operand.Value & 0xFFFFFF), null, 0, bits, ByteOrder.BigEndian, alignment);
        }
        return null;
    }
}
