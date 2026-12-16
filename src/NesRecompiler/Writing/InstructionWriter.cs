using NesRecompiler.Decoding;

namespace NesRecompiler.Writing;

public sealed class InstructionWriter
{
    public string Write(Instruction instruction, string? operandName = null)
    {
        var opcode = $"0x{instruction.Opcode:X2}";
        var operand = operandName ?? instruction.Mode switch
        {
            AddressMode.Absolute or AddressMode.AbsoluteX or AddressMode.AbsoluteY or AddressMode.Indirect
                => $"0x{instruction.Operand:X4}",
            _ => $"0x{instruction.Operand:X2}"
        };
        var operation = instruction.Operation;
        if (instruction.Mode == AddressMode.Implied)
        {
            if (operation == Operation.Discard)
            {
                return $"machine.DiscardImplied({opcode});";
            }
            return $"machine.{operation}();";
        }
        if (instruction.Mode == AddressMode.Accumulator)
        {
            return $"machine.ModifyAccumulator({opcode}, machine.{operation});";
        }
        if (instruction.Mode == AddressMode.Relative || operation is Operation.JumpAbsolute or Operation.JumpIndirect
            or Operation.JumpToSubroutine or Operation.LoadXImmediate or Operation.LoadAccumulatorImmediate
            or Operation.LoadAccumulatorAbsolute or Operation.StoreAccumulatorZeroPage or Operation.StoreAccumulatorAbsolute)
        {
            return $"machine.{operation}({operand});";
        }
        if (instruction.Mode == AddressMode.Immediate)
        {
            return $"machine.{operation}(machine.Immediate({opcode}, {operand}));";
        }

        if (operation is Operation.StoreHighAccumulatorAndX or Operation.StoreHighStack
            or Operation.StoreHighX or Operation.StoreHighY)
        {
            var source = instruction.Mode switch
            {
                AddressMode.IndirectIndexed => $"machine.ZeroPagePointer({opcode}, {operand})",
                _ => $"machine.Absolute({opcode}, {operand})"
            };
            return $"machine.{operation}({source});";
        }
        var store = operation is Operation.StoreAccumulator or Operation.StoreX or Operation.StoreY
            or Operation.StoreAccumulatorAndX;
        var modify = operation is Operation.ShiftLeft or Operation.ShiftRight or Operation.RotateLeft
            or Operation.RotateRight or Operation.Increment or Operation.Decrement
            or Operation.ShiftLeftOr or Operation.RotateLeftAnd or Operation.ShiftRightExclusiveOr
            or Operation.RotateRightAdd or Operation.DecrementCompare or Operation.IncrementSubtract;
        var arguments = $"{opcode}, {operand}";
        if (instruction.Mode is AddressMode.AbsoluteX or AddressMode.AbsoluteY or AddressMode.IndirectIndexed
            && (store || modify))
        {
            arguments += ", alwaysRead: true";
        }
        var address = $"machine.{instruction.Mode}({arguments})";
        if (modify)
        {
            return $"machine.ModifyMemory({address}, machine.{operation});";
        }
        if (store)
        {
            if (operation == Operation.StoreAccumulatorAndX)
            {
                return $"machine.Store({address}, (byte)(machine.Accumulator & machine.State.X));";
            }
            var register = operation switch
            {
                Operation.StoreX => "X",
                Operation.StoreY => "Y",
                _ => "Accumulator"
            };
            return $"machine.Store({address}, machine.State.{register});";
        }
        return $"machine.{operation}(machine.ReadOperand({address}));";
    }
}
