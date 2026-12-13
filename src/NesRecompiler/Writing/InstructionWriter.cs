using NesRecompiler.Decoding;

namespace NesRecompiler.Writing;

public sealed class InstructionWriter
{
    public string Write(Instruction instruction)
    {
        return instruction.Operation switch
        {
            Operation.TransferXToStackPointer => "machine.TransferXToStackPointer();",
            Operation.BranchIfPositive => $"machine.BranchIfPositive(0x{instruction.Operand:X2});",
            Operation.LoadAccumulatorImmediate => $"machine.LoadAccumulatorImmediate(0x{instruction.Operand:X2});",
            Operation.LoadAccumulatorAbsolute => $"machine.LoadAccumulatorAbsolute(0x{instruction.Operand:X4});",
            Operation.LoadXImmediate => $"machine.LoadXImmediate(0x{instruction.Operand:X2});",
            Operation.StoreAccumulatorZeroPage => $"machine.StoreAccumulatorZeroPage(0x{instruction.Operand:X2});",
            Operation.StoreAccumulatorAbsolute => $"machine.StoreAccumulatorAbsolute(0x{instruction.Operand:X4});",
            Operation.ClearDecimal => "machine.ClearDecimal();",
            Operation.SetInterruptDisable => "machine.SetInterruptDisable();",
            Operation.JumpAbsolute => $"machine.JumpAbsolute(0x{instruction.Operand:X4});",
            Operation.JumpToSubroutine => $"machine.JumpToSubroutine(0x{instruction.Operand:X4});",
            Operation.ReturnFromSubroutine => "machine.ReturnFromSubroutine();",
            _ => throw new NotSupportedException(instruction.Operation.ToString())
        };
    }
}
