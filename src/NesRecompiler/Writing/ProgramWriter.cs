using NesRecompiler.Decoding;

namespace NesRecompiler.Writing;

internal sealed class ProgramWriter
{
    private readonly InstructionWriter instructionWriter = new();

    public string Write(IReadOnlyList<Instruction> instructions, string imageSha256, bool banked = false)
    {
        var pages = instructions.GroupBy(i => banked switch
        {
            true => i.ProgramOffset >> 8,
            false => i.Address >> 8
        }).OrderBy(page => page.Key).ToArray();
        var key = banked switch
        {
            true => "machine.ProgramOffset(0)",
            false => "machine.ProgramCounter"
        };
        Func<IGrouping<int, Instruction>, string> write = WritePage;
        if (banked)
        {
            write = WriteBankPage;
        }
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

                    switch ({{key}} >> 8)
                    {
            {{string.Join(Environment.NewLine, dispatch)}}
                        default: throw Missing(machine);
                    }
                }

                private InvalidOperationException Missing(RecompiledMachine machine)
                {
                    return new InvalidOperationException($"No compiled code at CPU ${machine.ProgramCounter:X4}, PRG ${machine.ProgramOffset(0):X4}.");
                }

            {{string.Join(Environment.NewLine, pages.Select(write))}}
            }
            """;
    }

    private string WriteBankPage(IGrouping<int, Instruction> page)
    {
        var cases = page.Select(instruction =>
        {
            var guard = "";
            if (instruction.NextAddress > 8192)
            {
                guard = MappingGuard(instruction);
            }
            return $"            case 0x{instruction.ProgramOffset:X5}{guard}: {instructionWriter.Write(instruction)} return;";
        });
        return $$"""
                private void Page{{page.Key:X2}}(RecompiledMachine machine)
                {
                    switch (machine.ProgramOffset(0))
                    {
            {{string.Join(Environment.NewLine, cases)}}
                        default: throw Missing(machine);
                    }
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

    private string MappingGuard(Instruction instruction)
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

        return guard;
    }

    private string WriteCase(Instruction instruction)
    {
        var guard = MappingGuard(instruction);
        var statement = instructionWriter.Write(instruction);
        return $"""
                        case (0x{instruction.Address:X4}, 0x{instruction.ProgramOffset:X4}){guard}:
                            {statement}
                            return;
            """;
    }
}
