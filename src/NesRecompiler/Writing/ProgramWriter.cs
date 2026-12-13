using NesRecompiler.Decoding;

namespace NesRecompiler.Writing;

internal sealed class ProgramWriter
{
    private readonly InstructionWriter instructionWriter = new();

    public string Write(IReadOnlyList<Instruction> instructions, string imageSha256)
    {
        var pages = instructions.OrderBy(i => i.Address).GroupBy(i => i.Address >> 8).ToArray();
        var dispatch = pages.Select(page => $"            case 0x{page.Key:X2}: Page{page.Key:X2}(machine); return;");
        return $$"""
            using System;
            using NesRecompiler.Runtime;

            public sealed class RecompiledProgram : IRecompiledProgram
            {
                public void Step(RecompiledMachine machine)
                {
                    machine.RequireImage("{{imageSha256}}");
                    if (machine.TryEnterInterrupt())
                    {
                        return;
                    }

                    switch (machine.ProgramCounter >> 8)
                    {
            {{string.Join(Environment.NewLine, dispatch)}}
                        default: throw Missing(machine);
                    }
                }

                private InvalidOperationException Missing(RecompiledMachine machine)
                {
                    return new InvalidOperationException($"No compiled code at CPU ${machine.ProgramCounter:X4}, PRG ${machine.ProgramOffset(0):X4}.");
                }

            {{string.Join(Environment.NewLine, pages.Select(WritePage))}}
            }
            """;
    }

    private string WritePage(IGrouping<int, Instruction> page)
    {
        return $$"""
                private void Page{{page.Key:X2}}(RecompiledMachine machine)
                {
                    switch (machine.ProgramCounter, machine.ProgramOffset(0))
                    {
            {{string.Join(Environment.NewLine, page.Select(WriteCase))}}
                        default: throw Missing(machine);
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
