using System.Text;
using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Writing;

internal sealed class DataWriter
{
    public void Write(Dictionary<string, string> files, NromCartridge cartridge, ExecutionMap map, IEnumerable<ushort> ram)
    {
        var constants = ram.Select(address => address switch
        {
            < 256 => $"    public const byte Ram_{address:X4} = 0x{address:X2};",
            _ => $"    public const ushort Ram_{address:X4} = 0x{address:X4};"
        });
        files["Recompiled/Data/Ram.cs"] = $$"""
            internal sealed class Ram
            {
            {{string.Join(Environment.NewLine, constants)}}
            }
            """;

        var code = new HashSet<int>();
        foreach (var instruction in map.Visited.Keys)
        {
            code.Add(instruction.ProgramOffset);
            if (instruction.OperandOffset is int low)
            {
                code.Add(low);
            }
            if (instruction.HighOffset is int high)
            {
                code.Add(high);
            }
        }
        var rows = new List<string> { "PRG\tTable\tAlsoInstructionByte\tReaderPRG" };
        var install = new List<string>();
        foreach (var bank in map.Data.Keys.Order().GroupBy(offset => offset / 8192))
        {
            var body = new StringBuilder();
            var offsets = bank.ToArray();
            for (var first = 0; first < offsets.Length;)
            {
                var end = first + 1;
                while (end < offsets.Length && offsets[end] == offsets[end - 1] + 1 && end - first < 256)
                {
                    end++;
                }
                var start = offsets[first];
                var table = $"Table_{start:X5}";
                body.AppendLine($"        ReadOnlySpan<byte> {table} =");
                body.AppendLine("        [");
                foreach (var line in offsets[first..end].Chunk(16))
                {
                    var values = line.Select(offset => $"0x{cartridge.ProgramRom.Span[offset]:X2}");
                    body.AppendLine($"            {string.Join(", ", values)},");
                    foreach (var offset in line)
                    {
                        var readers = string.Join(",", map.Data[offset].Order().Select(reader => reader.ToString("X5")));
                        rows.Add($"{offset:X5}\t{table}\t{code.Contains(offset)}\t{readers}");
                    }
                }
                body.AppendLine("        ];");
                body.AppendLine($"        console.DefineTable(0x{start:X5}, {table});");
                first = end;
            }

            install.Add($"        LoadRom_{bank.Key:X2}(console);");
            files[$"Recompiled/Data/Rom_{bank.Key:X2}.cs"] = $$"""
                using System;
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private void LoadRom_{{bank.Key:X2}}(DendyConsole console)
                    {
                {{body.ToString().TrimEnd()}}
                    }
                }
                """;
        }
        files["tables.tsv"] = string.Join(Environment.NewLine, rows);
        files["Recompiled/Data/ProgramData.cs"] = $$"""
            using NesRecompiler.Runtime;

            public sealed partial class RecompiledProgram : IProgramData
            {
                public void Install(DendyConsole console)
                {
            {{string.Join(Environment.NewLine, install)}}
                }
            }
            """;
    }
}
