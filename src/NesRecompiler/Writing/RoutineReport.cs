using NesRecompiler.Decoding;
using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameGuide
{
    private readonly ExecutionMap map;
    private readonly ObjectTable[] tables;
    private readonly HashSet<int> loops;
    private readonly HashSet<int> spriteWrites;
    private readonly Dictionary<int, string> names = [];
    private readonly List<string> phases = [];
    private readonly List<(int Address, int Control, int Closer)> relations = [];
    private readonly List<string> code = [];

    public GameGuide(ExecutionMap map)
    {
        this.map = map;
        tables = map.ObjectTables().ToArray();
        loops = tables.Select(table => table.Start).ToHashSet();
        spriteWrites = map.Fields.Values.Where(field => field.SpriteBuffer)
            .SelectMany(field => field.Writers.Keys).ToHashSet();
        foreach (var field in map.Fields.Values)
        {
            var (kind, _) = field.Classify(map.Snapshots);
            if (kind is not ("Unknown" or "Constant"))
            {
                names[field.Address] = kind;
            }
        }
        foreach (var table in tables)
        {
            foreach (var start in table.Bases)
            {
                for (var index = 0; index < table.Count; index++)
                {
                    names[start + table.Stride * index] = "ObjectField";
                }
            }
        }
        foreach (var response in map.Responses.Where(item => item.Change.EndsWith("/frame")))
        {
            names[response.Address] = response.Button + "Response";
        }
    }

    public string RamName(int address)
    {
        var name = $"Ram_{address:X4}";
        if (names.TryGetValue(address, out var suffix))
        {
            name += "_" + suffix;
        }
        return name;
    }

    public string Path(string name, Instruction start) => name switch
    {
        "Reset" => "Reset.cs",
        "Nmi" or "Irq" => "Interrupts.cs",
        _ => $"Routines/Bank_{start.ProgramOffset / 8192:X2}/{name}.cs"
    };

    public string Method(string name, List<Instruction> body)
    {
        if (name is "Reset" or "Nmi" or "Irq")
        {
            return name;
        }
        var role = Labels(body).Select(label => label.Split('@')[0]).FirstOrDefault(label => label != "RomRead");
        if (role != null)
        {
            return name + "_" + role;
        }
        return name;
    }

    private List<string> Labels(List<Instruction> body)
    {
        var roles = new List<string>();
        foreach (var instruction in body.OrderBy(site => site.ProgramOffset))
        {
            var offset = instruction.ProgramOffset;
            if (map.Roles.TryGetValue(instruction, out var labels))
            {
                roles.AddRange(labels.Order().Select(label => $"{label}@{offset:X5}"));
            }
            if (loops.Contains(offset))
            {
                roles.Add($"ObjectLoop@{offset:X5}");
            }
            if (spriteWrites.Contains(offset))
            {
                roles.Add($"SpriteWrite@{offset:X5}");
            }
        }
        return roles;
    }

    public void Write(Dictionary<string, string> files, Dictionary<Instruction, string> owners)
    {
        var routines = new List<string> { "EntryPRG\tMethod\tRolesAtPRG\tEvidence\tFile" };
        foreach (var (_, body) in map.Routines())
        {
            var name = owners[body[0]];
            var roles = Labels(body);
            var path = "Recompiled/" + Path(name, body[0]);
            var evidence = map.Snapshots.Count switch { 0 => "static", _ => "trace" };
            routines.Add($"{body[0].ProgramOffset:X5}\t{name}\t{string.Join(",", roles)}\t{evidence}\t{path}");
            var summary = roles.DistinctBy(role => role.Split('@')[0]).Where(role => !role.StartsWith("RomRead")).ToArray();
            if (summary.Length > 0)
            {
                var location = path;
                if (!path.EndsWith("/" + name + ".cs"))
                {
                    location += " " + name;
                }
                var line = $"{location} {string.Join(" ", summary)}";
                code.Add(line);
                var offsets = body.Where(site => map.Roles.ContainsKey(site) || loops.Contains(site.ProgramOffset)
                    || spriteWrites.Contains(site.ProgramOffset)).Select(site => site.ProgramOffset);
                checks[line] = $"run.Executed({Numbers(offsets)})";
            }
        }
        files["routines.tsv"] = string.Join(Environment.NewLine, routines);
        WritePhases(files, map, owners);
        WriteRelations(files, map, tables);
        files["map.txt"] = Overview();
        if (map.Snapshots.Count > 0)
        {
            WriteFacts(files);
        }
    }

    private void WritePhases(Dictionary<string, string> files, ExecutionMap map, Dictionary<Instruction, string> owners)
    {
        var rows = new List<string> { "Phase\tFirstFrame\tLastFrame\tMethods\tChangedStates\tNewRomReadersPRG\tEvidence" };
        var methods = map.FrameSites.Select(sites => string.Join(",", sites.Select(site => owners[site]).Distinct().Order())).ToArray();
        var states = map.Fields.Values.Where(field => field.Classify(map.Snapshots).Kind == "State").ToArray();
        for (var start = 0; start < methods.Length;)
        {
            var end = start + 1;
            while (end < methods.Length && methods[start] == methods[end])
            {
                end++;
            }
            var labels = methods[start].Split(',');
            var summary = string.Join(",", labels.Take(3));
            if (labels.Length > 3)
            {
                summary += $" and {labels.Length - 3} more";
            }
            var line = $"{start + 1}..{end} {summary}";
            phases.Add(line);
            var common = map.FrameSites[start].Where(site => Enumerable.Range(start, end - start)
                .All(index => map.FrameSites[index].Contains(site))).Select(site => site.ProgramOffset);
            checks[line] = $"run.Visits({start + 1}, {end}, {Numbers(common)})";
            var changed = states.Where(field => start > 0 && map.Snapshots[start][field.Address] != map.Snapshots[start - 1][field.Address])
                .Select(field => $"{field.Address:X4}").Order();
            var readers = map.FrameSites[start].Where(site => map.Roles.GetValueOrDefault(site)?.Contains("RomRead") == true &&
                (start == 0 || !map.FrameSites[start - 1].Contains(site))).Select(site => $"{site.ProgramOffset:X5}").Order();
            rows.Add($"{rows.Count}\t{start + 1}\t{end}\t{methods[start]}\t{string.Join(",", changed)}\t{string.Join(",", readers)}\ttrace");
            start = end;
        }
        files["phases.tsv"] = string.Join(Environment.NewLine, rows);
    }

    private void WriteRelations(Dictionary<string, string> files, ExecutionMap map, ObjectTable[] tables)
    {
        var rows = new List<string> { "Field\tInputField\tCloser\tIntervals\tCountersChangedAtEquality\tEvidence" };
        var counters = map.Fields.Values.Where(field => field.Classify(map.Snapshots).Kind == "Counter").ToArray();
        var controls = map.Responses.Where(response => response.Change.EndsWith("/frame")).Select(response => response.Address).Distinct();
        var fields = tables.SelectMany(table => table.Bases.SelectMany(start =>
            Enumerable.Range(0, table.Count).Select(index => start + index * table.Stride))).Distinct().Order().ToArray();
        foreach (var control in controls)
        {
            foreach (var address in fields)
            {
                if (address == control)
                {
                    continue;
                }
                var closer = 0;
                var matches = new SortedSet<string>();
                for (var index = 1; index < map.Snapshots.Count; index++)
                {
                    var before = map.Snapshots[index - 1];
                    var after = map.Snapshots[index];
                    var distance = Math.Abs(after[address] - after[control]);
                    if (after[address] != before[address] && distance < Math.Abs(before[address] - before[control]))
                    {
                        closer++;
                    }
                    if (distance == 0)
                    {
                        foreach (var counter in counters.Where(field => before[field.Address] != after[field.Address]))
                        {
                            matches.Add($"{counter.Address:X4}@{index + 1}");
                        }
                    }
                }
                if (closer >= 3 && closer * 2 >= map.Snapshots.Count - 1)
                {
                    relations.Add((address, control, closer));
                }
                if (closer > 0 || matches.Count > 0)
                {
                    rows.Add($"{address:X4}\t{control:X4}\t{closer}\t{map.Snapshots.Count - 1}\t{string.Join(",", matches)}\ttrace+input experiment");
                }
            }
        }
        files["relations.tsv"] = string.Join(Environment.NewLine, rows);
    }
}
