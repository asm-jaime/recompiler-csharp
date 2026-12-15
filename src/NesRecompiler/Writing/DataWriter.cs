using System.Text;
using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Writing;

internal sealed class DataWriter(GameGuide guide)
{
    private string Sites(Dictionary<int, long> sites)
    {
        return string.Join(",", sites.OrderBy(pair => pair.Key).Select(pair => pair.Key switch
        {
            -1 => $"interrupt:{pair.Value}",
            _ => $"{pair.Key:X5}:{pair.Value}"
        }));
    }

    public void Write(Dictionary<string, string> files, NromCartridge cartridge, ExecutionMap map, IEnumerable<ushort> ram)
    {
        var fields = map.Fields.Values.OrderBy(field => field.Address).Select(field =>
        {
            var (kind, detail) = field.Classify(map.Snapshots);
            return $"{field.Address:X4}\t{Sites(field.Writers)}\t{Sites(field.Readers)}\t{field.FirstFrame}\t{field.LastFrame}\t" +
            $"{field.Values.Min():X2}\t{field.Values.Max():X2}\t{field.Values.Count}\t{kind}\t{detail}\ttrace";
        });
        files["fields.tsv"] = string.Join(Environment.NewLine, fields.Prepend(
            "Address\tWritersPRG\tReadersPRG\tFirstFrame\tLastFrame\tMin\tMax\tDistinct\tKind\tDetail\tEvidence"));
        var tables = map.ObjectTables().ToArray();
        var inputs = map.Responses.Select(response =>
        {
            var matches = tables.Where(table => table.Bases.Any(start =>
                response.Address >= start && response.Address < start + table.Count * table.Stride &&
                (response.Address - start) % table.Stride == 0));
            var related = matches.Select(table => table.Bases[0].ToString("X4")).ToList();
            if (response.Coordinate is { } sprite)
            {
                related.Add($"OAM{sprite.Slot}.{sprite.Component}");
            }
            var bases = string.Join(",", related);
            return $"{response.Button}\t{response.Address:X4}\t{response.First}\t{response.Differences}\t{response.Change}\t" +
                $"{response.ExtraWrites}\t{bases}\t{map.ProbeStart}\tinput experiment";
        });
        files["input.tsv"] = string.Join(Environment.NewLine, inputs.Prepend(
            "Button\tAddress\tFirstDifference\tFramesDifferent\tDeltaVsBaseline\tExtraWrites\tTablesOrSprites\tHeldFrom\tEvidence"));
        var objects = tables.Select(table =>
            $"{table.Bases[0]:X4}\t{table.Count}\t{table.Stride}\t{table.Register}\t{table.Start:X5}\t{table.End:X5}\t" +
            string.Join(",", table.Bases.Select(address => address.ToString("X4"))) + "\t" +
            string.Join(",", table.Sites.Select(offset => offset.ToString("X5"))) + "\ttrace");
        files["objects.tsv"] = string.Join(Environment.NewLine, objects.Prepend(
            "Base\tEntries\tStride\tIndex\tLoopPRG\tBranchPRG\tFields\tSitesPRG\tEvidence"));
        var sprites = map.Sprites.OrderBy(sprite => sprite.Slot).ThenBy(sprite => sprite.Component)
            .Select(sprite => $"{sprite.Slot}\t{sprite.Component}\t{sprite.Buffer:X4}\t{sprite.Source:X4}\t{sprite.Site:X5}\ttrace");
        files["sprites.tsv"] = string.Join(Environment.NewLine, sprites.Prepend("Slot\tComponent\tBuffer\tSource\tUploadPRG\tEvidence"));
        var constants = ram.Select(address => address switch
        {
            < 256 => $"    public const byte {guide.RamName(address)} = 0x{address:X2};",
            _ => $"    public const ushort {guide.RamName(address)} = 0x{address:X4};"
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
                    console.Cpu.RequireImage("{{cartridge.ImageSha256}}");
            {{string.Join(Environment.NewLine, install)}}
                }
            }
            """;
    }
}
