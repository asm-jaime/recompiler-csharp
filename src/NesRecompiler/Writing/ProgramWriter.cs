using NesRecompiler.Decoding;

namespace NesRecompiler.Writing;

internal sealed class ProgramWriter
{
    private readonly InstructionWriter instructionWriter = new();

    public string Write(IReadOnlyList<Instruction> instructions, string imageSha256)
    {
        var cases = string.Join(Environment.NewLine, instructions.Select(WriteCase));
        return $$"""
            using System;
            using NesRecompiler.Runtime;

            public sealed class RecompiledProgram : IRecompiledProgram
            {
                public void Step(RecompiledMachine machine)
                {
                    machine.RequireImage("{{imageSha256}}");
                    if (machine.TryEnterIrq())
                    {
                        return;
                    }

                    switch (machine.ProgramCounter, machine.ProgramOffset(0))
                    {
            {{cases}}
                        default:
                            throw new InvalidOperationException($"No compiled code at CPU ${machine.ProgramCounter:X4}, PRG ${machine.ProgramOffset(0):X4}.");
                    }
                }
            }
            """;
    }

    private string WriteCase(Instruction instruction)
    {
        var guard = "";
        if (instruction.OperandOffset is int operand)
        {
            guard = $" when machine.ProgramOffset(1) == 0x{operand:X4}";
        }
        if (instruction.HighOffset is int high)
        {
            guard += $" && machine.ProgramOffset(2) == 0x{high:X4}";
        }

        var statement = instructionWriter.Write(instruction);
        return $"""
                        case (0x{instruction.Address:X4}, 0x{instruction.ProgramOffset:X4}){guard}:
                            {statement}
                            return;
            """;
    }
}
