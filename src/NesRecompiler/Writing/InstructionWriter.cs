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

        var store = operation is Operation.StoreAccumulator or Operation.StoreX or Operation.StoreY;
        var modify = operation is Operation.ShiftLeft or Operation.ShiftRight or Operation.RotateLeft
            or Operation.RotateRight or Operation.Increment or Operation.Decrement;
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
