using System.Linq.Expressions;
using GenesisRecompiler.Decoding;
using static System.Linq.Expressions.Expression;

namespace GenesisRecompiler.Runtime.Hardware;

public sealed class InstructionExpressions(RecompiledMachine machine, IRecompiledProgram program)
{
    public const uint Returned = uint.MaxValue;
    private readonly ConstantExpression cpu = Constant(machine);
    private readonly ConstantExpression game = Constant(program, typeof(IRecompiledProgram));

    public Expression Begin(uint address)
    {
        return Method(nameof(machine.Instruction), address, game);
    }

    public Expression Emit(Instruction instruction, bool liveAbsoluteSource = false)
    {
        var source = instruction.Source!;
        var destination = instruction.Destination!;
        var size = instruction.Size switch
        {
            OperandSize.Byte => RecompiledSize.Byte,
            OperandSize.Word => RecompiledSize.Word,
            _ => RecompiledSize.Long
        };
        var condition = (RecompiledCondition)instruction.Condition;
        var operation = instruction.Operation;
        var name = operation.ToString();
        var next = instruction.Next;
        Expression Source()
        {
            if (liveAbsoluteSource)
            {
                var extension = instruction.Address + 2;
                if (source.Mode == AddressingMode.AbsoluteShort)
                {
                    var word = Method(nameof(machine.ReadMemory), extension, RecompiledSize.Word);
                    return Method(nameof(machine.Absolute), Expression.Convert(Expression.Convert(word, typeof(short)), typeof(uint)));
                }

                return Method(nameof(machine.Absolute), Method(nameof(machine.ReadMemory), extension, RecompiledSize.Long));
            }

            return Location(source, size);
        }

        Expression Destination() => Location(destination, size);
        Expression JumpTarget() => Method(nameof(machine.InstructionAddress), Property(Source(), nameof(RecompiledLocation.Address)));
        Expression Binary(string method) => Method(method, size, Source(), Destination());
        Expression BranchIf(Expression test) => Condition(test, Constant(instruction.Target), Constant(next));

        return operation switch
        {
            Operation.NoOperation => Empty(),
            Operation.Reset => Method(nameof(machine.ResetDevices)),
            Operation.Stop => Block(Method(nameof(machine.Stop), (ushort)source.Value, next), Constant(next)),
            Operation.Branch => BranchIf(Method(nameof(machine.Condition), condition)),
            Operation.DecrementAndBranch => BranchIf(Method(nameof(machine.DecrementAndBranch), condition, destination.Register)),
            Operation.Jump => JumpTarget(),
            Operation.JumpToSubroutine => Subroutine(JumpTarget(), next),
            Operation.BranchToSubroutine => Subroutine(Constant(instruction.Target), next),
            Operation.Return or Operation.ReturnFromException => Block(Method(name), Constant(Returned)),
            Operation.ReturnAndRestore => Block(Method(nameof(machine.ReturnAndRestoreConditionCodes)), Constant(Returned)),
            Operation.LineA => InvokeRoutine(Method(nameof(machine.EnterException), 10, instruction.Address), next),
            Operation.LineF => InvokeRoutine(Method(nameof(machine.EnterException), 11, instruction.Address), next),
            Operation.DivideSigned or Operation.DivideUnsigned => Condition(Method($"Try{name}", Source(), destination.Register),
                Constant(next), ExceptionHandler(5, next)),
            Operation.Trap => ExceptionHandler(32 + instruction.Data, next),
            Operation.TrapOnOverflow => Condition(Method(nameof(machine.Condition), RecompiledCondition.OverflowSet),
                ExceptionHandler(7, next), Constant(next)),
            Operation.Check => CheckBounds(instruction),
            Operation.Move or Operation.MovePeripheral or Operation.AddExtended or Operation.SubtractExtended => Binary(name),
            Operation.MoveQuick => Method(name, (int)source.Value, destination.Register),
            Operation.LoadEffectiveAddress or Operation.MultiplySigned or Operation.MultiplyUnsigned
                => Method(name, Source(), destination.Register),
            Operation.MoveAddress or Operation.AddAddress or Operation.SubtractAddress or Operation.CompareAddress =>
                Method(name, size, Source(), destination.Register),
            Operation.PushEffectiveAddress or Operation.MoveToStatus or Operation.MoveToConditionCodes => Method(name, Source()),
            Operation.AddQuick when destination.Mode == AddressingMode.AddressRegister =>
                Method(nameof(machine.AddAddress), size, Source(), destination.Register),
            Operation.SubtractQuick when destination.Mode == AddressingMode.AddressRegister =>
                Method(nameof(machine.SubtractAddress), size, Source(), destination.Register),
            Operation.Add or Operation.AddImmediate or Operation.AddQuick => Binary(nameof(machine.Add)),
            Operation.Subtract or Operation.SubtractImmediate or Operation.SubtractQuick => Binary(nameof(machine.Subtract)),
            Operation.Compare or Operation.CompareImmediate or Operation.CompareMemory => Binary(nameof(machine.Compare)),
            Operation.And or Operation.AndImmediate => Binary(nameof(machine.And)),
            Operation.Or or Operation.OrImmediate => Binary(nameof(machine.Or)),
            Operation.ExclusiveOr or Operation.ExclusiveOrImmediate => Binary(nameof(machine.ExclusiveOr)),
            Operation.AddDecimal or Operation.SubtractDecimal => Method(name, Source(), Destination()),
            Operation.AndToStatus or Operation.OrToStatus or Operation.ExclusiveOrToStatus => Method(name.Replace("ToStatus", "Status"), (ushort)source.Value),
            Operation.AndToConditionCodes or Operation.OrToConditionCodes or Operation.ExclusiveOrToConditionCodes =>
                Method(name.Replace("ToConditionCodes", "ConditionCodes"), (byte)source.Value),
            Operation.Clear or Operation.Test or Operation.Negate or Operation.NegateExtended or Operation.Not => Method(name, size, Destination()),
            Operation.NegateDecimal or Operation.TestAndSet or Operation.MoveFromStatus => Method(name, Destination()),
            Operation.Extend => Method(name, size, destination.Register),
            Operation.Swap or Operation.MoveFromUserStack => Method(name, destination.Register),
            Operation.Exchange => Method(name, Register(source), Register(destination)),
            Operation.SetConditional => Method(name, condition, Destination()),
            Operation.ArithmeticShiftLeft or Operation.ArithmeticShiftRight or Operation.LogicalShiftLeft or Operation.LogicalShiftRight
                or Operation.RotateLeft or Operation.RotateRight or Operation.RotateExtendLeft or Operation.RotateExtendRight =>
                Shift(operation, source, size, Destination()),
            Operation.BitTest or Operation.BitChange or Operation.BitClear or Operation.BitSet =>
                Method(nameof(machine.Bit), Enum.Parse<RecompiledBitOperation>(name[3..]), BitNumber(source), Destination()),
            Operation.Link => Method(name, source.Register, (int)destination.Value),
            Operation.Unlink or Operation.MoveToUserStack => Method(name, source.Register),
            Operation.MoveMultiple => Multiple(instruction, size),
            _ => throw new NotSupportedException($"{instruction.Address:X6} {name} cannot be recompiled on demand")
        };
    }

    private Expression CheckBounds(Instruction instruction)
    {
        var source = instruction.Source!;
        var bound = Variable(typeof(RecompiledLocation));
        var check = Condition(Method(nameof(machine.OutsideBounds), bound, instruction.Destination!.Register),
            ExceptionHandler(6, instruction.Next), Constant(instruction.Next));
        if (source.IsMemory)
        {
            var faultReturn = source.Mode switch
            {
                AddressingMode.PreDecrement => instruction.Address + 4,
                AddressingMode.AbsoluteShort or AddressingMode.AbsoluteLong => instruction.Next,
                _ => instruction.Address + 2
            };
            var address = Property(bound, nameof(RecompiledLocation.Address));
            var programSpace = source.Mode is AddressingMode.ProgramDisplacement or AddressingMode.ProgramIndexed;
            var handler = Method(nameof(machine.ReadAddressError), address, (ushort)instruction.Data, faultReturn, programSpace);
            check = Condition(NotEqual(And(address, Constant(1u)), Constant(0u)), InvokeRoutine(handler, instruction.Next), check);
        }

        return Block([bound], Assign(bound, Location(source, RecompiledSize.Word)), check);
    }

    private Expression Subroutine(Expression target, uint next)
    {
        return Block(Method(nameof(machine.CallSubroutine), game, target, next), Constant(next));
    }

    private Expression ExceptionHandler(int vector, uint next)
    {
        return InvokeRoutine(Method(nameof(machine.EnterException), vector, next), next);
    }

    private Expression InvokeRoutine(Expression target, uint next)
    {
        return Block(Call(game, nameof(IRecompiledProgram.Call), null, target), Method(nameof(machine.RequireReturn), next), Constant(next));
    }

    private Expression Location(Operand operand, RecompiledSize size)
    {
        var register = operand.Register;
        var value = operand.Value;
        return operand.Mode switch
        {
            AddressingMode.DataRegister => Method(nameof(machine.Data), register),
            AddressingMode.AddressRegister => Method(nameof(machine.Address), register),
            AddressingMode.Indirect => Method(nameof(machine.Indirect), register),
            AddressingMode.PostIncrement => Method(nameof(machine.PostIncrement), register, size),
            AddressingMode.PreDecrement => Method(nameof(machine.PreDecrement), register, size),
            AddressingMode.Displacement => Method(nameof(machine.Displacement), register, operand.Displacement),
            AddressingMode.Indexed => Method(nameof(machine.Indexed), register, operand.Displacement, operand.IndexRegister, operand.LongIndex),
            AddressingMode.ProgramIndexed => Method(nameof(machine.ProgramIndexed), value & 0xFFFFFF, operand.IndexRegister, operand.LongIndex),
            AddressingMode.ProgramDisplacement => Method(nameof(machine.Absolute), value & 0xFFFFFF),
            AddressingMode.AbsoluteShort or AddressingMode.AbsoluteLong => Method(nameof(machine.Absolute), value),
            _ => Method(nameof(machine.Immediate), value)
        };
    }

    private Expression Multiple(Instruction instruction, RecompiledSize size)
    {
        var mask = (ushort)instruction.Data;
        if (instruction.Destination is { Mode: AddressingMode.PreDecrement } stack)
        {
            ushort reversed = 0;
            for (var index = 0; index < 16; index++)
            {
                reversed = (ushort)((reversed << 1) | ((mask >> index) & 1));
            }

            return Method(nameof(machine.MoveMultipleToPreDecrement), size, reversed, stack.Register);
        }

        if (instruction.Destination is { } destination)
        {
            return Method(nameof(machine.MoveMultipleToMemory), size, mask, Location(destination, size));
        }

        if (instruction.Source is { Mode: AddressingMode.PostIncrement } pointer)
        {
            return Method(nameof(machine.MoveMultipleFromPostIncrement), size, mask, pointer.Register);
        }

        return Method(nameof(machine.MoveMultipleFromMemory), size, mask, Location(instruction.Source!, size));
    }

    private Expression Shift(Operation operation, Operand? source, RecompiledSize size, Expression destination)
    {
        var kind = operation switch
        {
            Operation.ArithmeticShiftLeft or Operation.ArithmeticShiftRight => RecompiledShift.Arithmetic,
            Operation.LogicalShiftLeft or Operation.LogicalShiftRight => RecompiledShift.Logical,
            Operation.RotateLeft or Operation.RotateRight => RecompiledShift.Rotate,
            _ => RecompiledShift.RotateExtend
        };
        var left = operation is Operation.ArithmeticShiftLeft or Operation.LogicalShiftLeft or Operation.RotateLeft or Operation.RotateExtendLeft;
        Expression count = source switch
        {
            null => Constant(1),
            { Mode: AddressingMode.Immediate } => Constant((int)source.Value),
            _ => Method(nameof(machine.ShiftCount), source.Register)
        };
        return Method(nameof(machine.Shift), kind, left, size, count, destination);
    }

    private Expression BitNumber(Operand operand)
    {
        if (operand.Mode == AddressingMode.Immediate)
        {
            return Constant(operand.Value);
        }

        return ArrayIndex(Property(cpu, nameof(machine.DataRegisters)), Constant(operand.Register));
    }

    private int Register(Operand operand)
    {
        if (operand.Mode == AddressingMode.AddressRegister)
        {
            return operand.Register + 8;
        }

        return operand.Register;
    }

    private Expression Method(string name, params object[] arguments)
    {
        return Call(cpu, name, null, arguments.Select(value => value as Expression ?? Constant(value)).ToArray());
    }
}
