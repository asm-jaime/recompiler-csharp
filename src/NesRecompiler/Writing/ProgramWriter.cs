using NesRecompiler.Decoding;

namespace NesRecompiler.Writing;

internal sealed class ProgramWriter
{
    public string Write(IReadOnlyList<Instruction> instructions)
    {
        var cases = string.Join(Environment.NewLine, instructions.Select(WriteCase));
        return $$"""
            using System;
            using NesRecompiler.Runtime;

            public sealed class RecompiledProgram : IRecompiledProgram
            {
                public void Step(RecompiledMachine machine)
                {
                    switch (machine.ProgramCounter)
                    {
            {{cases}}
                        default:
                            throw new InvalidOperationException($"No compiled code at ${machine.ProgramCounter:X4}.");
                    }
                }
            }
            """;
    }

    private string WriteCase(Instruction instruction)
    {
        var statement = instruction.Operation switch
        {
            Operation.LoadAccumulatorImmediate => $"machine.LoadAccumulatorImmediate(0x{instruction.Operand:X2});",
            Operation.StoreAccumulatorZeroPage => $"machine.StoreAccumulatorZeroPage(0x{instruction.Operand:X2});",
            Operation.JumpAbsolute => $"machine.JumpAbsolute(0x{instruction.Operand:X4});",
            _ => throw new NotSupportedException(instruction.Operation.ToString())
        };
        return $"""
                        case 0x{instruction.Address:X4}:
                            {statement}
                            return;
            """;
    }
}
