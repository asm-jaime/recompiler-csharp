using NesRecompiler.Decoding;

namespace NesRecompiler.Writing;

internal sealed class ProgramWriter
{
    private readonly InstructionWriter instructionWriter = new();

    public string Write(IReadOnlyList<Instruction> instructions, string imageSha256, bool banked = false)
    {
        var pages = Pages(instructions, banked);
        var methods = pages.Select(page => Method($"Page{page.Key:X2}", page, banked, i => instructionWriter.Write(i)));
        return Main(pages.Select(page => page.Key), imageSha256, banked, string.Join(Environment.NewLine, methods));
    }

    public IGrouping<int, Instruction>[] Pages(IEnumerable<Instruction> instructions, bool banked)
    {
        return instructions.GroupBy(i => banked switch
        {
            true => i.ProgramOffset >> 8,
            false => i.Address >> 8
        }).OrderBy(page => page.Key).ToArray();
    }

    public string Main(IEnumerable<int> pages, string imageSha256, bool banked, string methods = "", bool copies = false)
    {
        var ram = copies switch
        {
            true => "StepRam(machine);",
            false => "machine.StepRamRoutine();"
        };
        var key = banked switch
        {
            true => "machine.ProgramOffset(0)",
            false => "machine.ProgramCounter"
        };
        var dispatch = pages.Select(page => $"            case 0x{page:X2}: Page{page:X2}(machine); return;");
        return $$"""
            using System;
            using NesRecompiler.Runtime;

            public sealed partial class RecompiledProgram : IRecompiledProgram
            {
                public void Step(RecompiledMachine machine)
                {
                    machine.RequireImage("{{imageSha256}}");
                    if (machine.TryEnterInterrupt())
                    {
                        return;
                    }
                    if (machine.ProgramCounter < 0x8000)
                    {
                        {{ram}}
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
                    return machine.MissingInstruction();
                }

            {{methods}}
            }
            """;
    }

    public string Method(string name, IEnumerable<Instruction> instructions, bool banked,
        Func<Instruction, string> statement, string fallback = "throw Missing(machine);",
        Action<Instruction, int>? locate = null)
    {
        var key = banked switch
        {
            true => "machine.ProgramOffset(0)",
            false => "machine.ProgramCounter"
        };
        var header = $$"""
                private void {{name}}(RecompiledMachine machine)
                {
                    switch ({{key}})
                    {
            """;
        var line = header.Count(character => character == '\n') + 1;
        var cases = instructions.Select(instruction =>
        {
            locate?.Invoke(instruction, line++);
            if (!banked)
            {
                var offsets = $"0x{instruction.ProgramOffset:X4}";
                if (instruction.OperandOffset is int operand)
                {
                    offsets += $", 0x{operand:X4}";
                }
                if (instruction.HighOffset is int high)
                {
                    offsets += $", 0x{high:X4}";
                }
                return $"            case 0x{instruction.Address:X4}: machine.RequireMapping({offsets}); {statement(instruction)} return;";
            }
            var guard = "";
            if (instruction.NextAddress > 8192)
            {
                guard = MappingGuard(instruction);
            }
            return $"            case 0x{instruction.ProgramOffset:X5}{guard}: {statement(instruction)} return;";
        });
        return $$"""
            {{header}}
            {{string.Join(Environment.NewLine, cases)}}
                        default: {{fallback}}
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
}
