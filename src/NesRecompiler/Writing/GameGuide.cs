using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameGuide
{
    private string Overview()
    {
        var count = map.Snapshots.Count;
        if (count == 0)
        {
            return """
                Dendy | static discovery only
                Start in Recompiled/Reset.cs. Match instructions.tsv Method to routines.tsv File.
                No runtime observations. Generate with --trace FRAMES [frame=buttons ...] for a gameplay map.
                """;
        }
        var lines = new List<string>
        {
            $"Dendy | trace of {count} frames | hex RAM and physical PRG offsets",
            "Start with a RAM address in fields.tsv. Follow WritersPRG to instructions.tsv, then Method to routines.tsv.",
            "Counts include both writes of a read-modify-write. Unreached candidates remain in unresolved.tsv."
        };
        void Add(string title, IEnumerable<string> items, int limit)
        {
            var rows = items.Take(limit).ToArray();
            if (rows.Length > 0)
            {
                lines.Add("");
                lines.Add(title);
                lines.AddRange(rows);
                facts.AddRange(rows);
            }
        }

        var selected = phases;
        if (phases.Count > 5)
        {
            selected = Enumerable.Range(0, 5).Select(index => phases[index * (phases.Count - 1) / 4]).ToList();
        }
        Add("PHASES  trace | phases.tsv", selected, 5);
        var coordinates = map.Responses.Where(item => item.Coordinate != null && item.Differences > 0)
            .OrderBy(item => item.First).ThenByDescending(item => item.Differences).ThenBy(item => item.Address)
            .DistinctBy(item => item.Button);
        var inputs = coordinates.Concat(map.Responses.Where(response => response.Change.EndsWith("/frame")))
            .DistinctBy(item => (item.Button, item.Address)).Take(6).Select(response =>
        {
            var line = $"{response.Button} ${response.Address:X4} {response.Change} from frame {response.First}";
            if (response.Coordinate is { } sprite)
            {
                line = $"{response.Button} sprite {sprite.Slot} {sprite.Component} buffer ${response.Address:X4} differs from frame {response.First}";
            }
            masks.Add(response.Mask);
            checks[line] = $"probe{response.Mask}.Matches(0x{response.Address:X4}, \"{response.Digest}\") && {Matches(response.Address)}";
            return line;
        });
        Add($"INPUT  experiment from frame {map.ProbeStart} vs unchanged replay | input.tsv", inputs, 6);
        if (map.IncompleteProbes.Count > 0)
        {
            lines.Add($"Incomplete probes omitted for {string.Join(", ", map.IncompleteProbes.Select(item => item.Split(' ')[0]))}.");
        }
        Add("OBJECTS  indexed loop candidates | objects.tsv, sprites.tsv, relations.tsv", ObjectLines(), 12);
        var fields = map.Fields.Values.Where(field => names.GetValueOrDefault(field.Address) is "Timer" or "Counter" or "Copy")
            .OrderBy(field => names[field.Address] == "Copy").ThenBy(field => field.Address);
        Add("RAM  trace patterns | fields.tsv, Recompiled/Data/Ram.cs", fields.Select(field =>
        {
            var line = $"{names[field.Address]} ${field.Address:X4} {field.Classify(map.Snapshots).Detail}";
            checks[line] = Matches(field.Address);
            return line;
        }), 6);
        Add("CODE  observed roles at PRG | routines.tsv",
            code.OrderByDescending(line => line.Contains("ControllerRead@") || line.Contains("ObjectLoop@")), 10);
        lines.Add("");
        lines.Add($"Replay with --record DIR {count} --watch-write HEX or --break PRG --ram FROM-TO");
        lines.Add("See editing.txt for frame ranges, inputs and checkpoints.");
        return string.Join(Environment.NewLine, lines);
    }

    private IEnumerable<string> ObjectLines()
    {
        foreach (var table in tables)
        {
            var header = $"${table.Bases[0]:X4} x{table.Count} stride {table.Stride} via {table.Register} at {table.Start:X5}..{table.End:X5}";
            checks[header] = string.Join(" && ", table.Bases.Select(address =>
                $"run.Touches({Numbers(table.Sites)}, 0x{address:X4}, {table.Count}, {table.Stride})"));
            yield return header;
            foreach (var address in table.Bases.Take(4))
            {
                var writers = map.Fields[address].Writers.Keys.Where(offset => offset >= 0).Order().ToArray();
                if (writers.Length > 0)
                {
                    var line = $"  ${address:X4} writers " + string.Join(",", writers.Take(6).Select(offset => offset.ToString("X5")));
                    checks[line] = $"run.Writes(0x{address:X4}, {Numbers(writers)})";
                    yield return line;
                }
            }
            foreach (var (address, control, closer) in relations.Where(item => table.Bases.Any(start =>
                item.Address >= start && item.Address < start + table.Count * table.Stride && (item.Address - start) % table.Stride == 0)))
            {
                var line = $"  ${address:X4} closer to ${control:X4} on {closer}/{map.Snapshots.Count - 1} intervals";
                checks[line] = $"run.Closer(0x{address:X4}, 0x{control:X4}, {closer})";
                yield return line;
            }
        }
    }
}
