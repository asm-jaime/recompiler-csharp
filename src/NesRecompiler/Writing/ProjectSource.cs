using NesRecompiler.Decoding;
using NesRecompiler.Discovery;
using NesRecompiler.Runtime;
using NesRecompiler.Writing;

namespace NesRecompiler;

public sealed class ProjectSource
{
    private readonly ProgramWriter writer = new();
    private readonly InstructionWriter operations = new();
    private readonly Dictionary<ushort, string> portNames = typeof(Ports).GetFields()
        .GroupBy(field => (ushort)field.GetRawConstantValue()!)
        .ToDictionary(group => group.Key, group => group.First().Name);

    public Dictionary<string, string> Write(Compilation compilation, NromCartridge cartridge, ExecutionMap map,
        IReadOnlyDictionary<string, string>? names = null, bool includeModTemplate = false)
    {
        var files = new Dictionary<string, string>();
        var banked = cartridge.HasBankedProgram;
        var pages = writer.Pages(compilation.Instructions, banked);
        files["RecompiledProgram.cs"] = writer.Main(pages.Select(page => page.Key), cartridge.ImageSha256, banked,
            copies: map.RamCode.Count > 0);
        if (map.RamCode.Count > 0)
        {
            WriteCopies(files, map);
        }

        var owners = new Dictionary<Instruction, string>();
        var locations = new Dictionary<Instruction, string>();
        var gameplay = new GameplayWriter(map, locations, names);
        gameplay.Write(files, cartridge.ImageSha256);
        if (includeModTemplate)
        {
            new Recompiler.Core.ModTemplate().AddTo(files, cartridge.ImageSha256, gameplay.Amounts.Targets);
        }
        var methods = new Dictionary<string, List<string>>();
        var ram = new SortedSet<ushort>();
        var guide = new GameGuide(map);
        var routines = map.Routines().Select(routine =>
            (Name: guide.Method(routine.Name, routine.Body), routine.Body)).ToArray();
        var roots = routines.ToDictionary(routine => routine.Body[0], routine => routine.Name);
        foreach (var (name, body) in routines)
        {
            var path = guide.Path(name, body[0]);
            foreach (var instruction in body)
            {
                owners.Add(instruction, name);
            }
            if (!methods.TryGetValue(path, out var list))
            {
                list = [];
                methods.Add(path, list);
            }
            var start = body[0];
            var entry = map.Visited[start].Min();
            list.Add($"    private const ushort Address_{name} = 0x{entry:X4};");
            var ordered = body.OrderBy(i => i.ProgramOffset < start.ProgramOffset).ThenBy(i => i.ProgramOffset);
            var methodLine = PartialHeader.Count(character => character == '\n') + 2 +
                list.Sum(item => item.Count(character => character == '\n') + 1);
            list.Add(writer.Method(name, ordered, banked, instruction =>
            {
                if (gameplay.Operations.TryGetValue(instruction, out var operation))
                {
                    return operation;
                }
                if (instruction.Operation is Operation.JumpToSubroutine or Operation.JumpAbsolute &&
                    map.Transfers.TryGetValue(instruction, out var targets) && targets.Count == 1 &&
                    roots.TryGetValue(targets.First(), out var destination) && map.Visited[targets.First()].Min() == instruction.Operand)
                {
                    return operations.Write(instruction, "Address_" + destination);
                }
                return operations.Write(instruction, Operand(instruction, ram, banked, guide));
            }, locate: (instruction, line) => locations.Add(instruction, $"Recompiled/{path}:{methodLine + line}")));
        }
        foreach (var (path, source) in methods)
        {
            files["Recompiled/" + path] = Partial(source);
        }
        foreach (var bank in pages.GroupBy(page => page.Key / 32))
        {
            var dispatch = new List<string>();
            var unresolved = new List<string>();
            foreach (var page in bank)
            {
                var known = page.Where(owners.ContainsKey).ToArray();
                var fallback = page.Where(i => !owners.ContainsKey(i)).ToArray();
                var method = $"Page{page.Key:X2}";
                var missing = "throw Missing(machine);";
                if (fallback.Length > 0)
                {
                    var other = method;
                    if (known.Length > 0)
                    {
                        other = $"Unresolved{page.Key:X2}";
                        missing = $"{other}(machine); return;";
                    }
                    var firstLine = PartialHeader.Count(character => character == '\n') + 2 +
                        unresolved.Sum(item => item.Count(character => character == '\n') + 1);
                    unresolved.Add(writer.Method(other, fallback, banked, instruction =>
                    {
                        if (gameplay.Operations.TryGetValue(instruction, out var operation))
                        {
                            return operation;
                        }
                        return operations.Write(instruction);
                    }, locate: (instruction, line) =>
                    {
                        if (gameplay.StaticSites.Contains(instruction))
                        {
                            locations.Add(instruction, $"Recompiled/Unresolved/Bank_{bank.Key:X2}.cs:{firstLine + line}");
                        }
                    }));
                }
                if (known.Length > 0)
                {
                    dispatch.Add(writer.Method(method, known, banked, i => $"{owners[i]}(machine);", missing));
                }
            }
            if (dispatch.Count > 0)
            {
                files[$"Recompiled/Dispatch/Bank_{bank.Key:X2}.cs"] = Partial(dispatch);
            }
            if (unresolved.Count > 0)
            {
                files[$"Recompiled/Unresolved/Bank_{bank.Key:X2}.cs"] = Partial(unresolved);
            }
        }

        guide.Write(files, owners);
        gameplay.WriteEvidence(files);
        var data = new DataWriter(guide);
        data.Write(files, cartridge, map, ram);
        files["instructions.tsv"] = Map(compilation.Instructions.Where(owners.ContainsKey), map, owners, locations);
        files["unresolved.tsv"] = Map(compilation.Instructions.Where(i => !owners.ContainsKey(i)), map, owners);
        files["transfers.tsv"] = string.Join(Environment.NewLine,
            map.Transfers.OrderBy(entry => entry.Key.ProgramOffset).SelectMany(entry =>
                entry.Value.Select(target => $"{entry.Key.ProgramOffset:X5}\t{entry.Key.Operation}\t{target.ProgramOffset:X5}\t{owners[target]}"))
            .Prepend("SourcePRG\tOperation\tTargetPRG\tMethod"));
        files["resources/graphics/sprites.tsv"] = Tiles(map.Tiles.Values.Where(use => use.Sample.Object >= 0));
        files["resources/graphics/backgrounds.tsv"] = Tiles(map.Tiles.Values.Where(use => use.Sample.Object < 0));
        files["resources/graphics/uses.tsv"] = string.Join(Environment.NewLine,
            map.Scenes.Values.SelectMany(scene => scene.Uses).Select(use => use.Row()).Prepend(Recompiler.Core.ResourceUse.Header));
        if (map.Scenes.Count > 0)
        {
            files["map.txt"] += Environment.NewLine +
                "Pick a tile in resources/index.html. See resources/graphics.txt for shared edits, packing and undo." +
                Environment.NewLine;
        }
        files["resources/index.html"] = new GraphicsIndex().Write(cartridge, map);
        return files;
    }

    private string Tiles(IEnumerable<TileUse> uses)
    {
        var rows = uses.OrderBy(use => use.Sample.Offset).ThenBy(use => use.FirstFrame).Select(use =>
        {
            var tile = use.Sample;
            var index = (tile.Offset % 1024) / 16;
            return $"chr-{tile.Offset / 1024:D3}.png\t{index % 8}\t{index / 8}\t{tile.Offset:X5}\t{tile.Pattern:X4}\t" +
                $"{tile.Palette % 4}\t{tile.Ink1:X2}\t{tile.Ink2:X2}\t{tile.Ink3:X2}\t{use.FirstFrame}\t{use.LastFrame}\t" +
                $"{tile.X}\t{tile.Y}\t{tile.Object}\t{(tile.Flags & 64) != 0}\t{(tile.Flags & 128) != 0}\t{(tile.Flags & 32) != 0}";
        });
        return string.Join(Environment.NewLine, rows.Prepend(
            "Sheet\tColumn\tRow\tCHR\tPPU\tPalette\tInk1\tInk2\tInk3\tFirstFrame\tLastFrame\tFirstX\tFirstY\tFirstOAM\tFlipX\tFlipY\tBehind"));
    }

    private string Map(IEnumerable<Instruction> instructions, ExecutionMap map, Dictionary<Instruction, string> owners,
        Dictionary<Instruction, string>? locations = null)
    {
        var rows = instructions.OrderBy(i => i.ProgramOffset).Select(instruction =>
        {
            var addresses = "";
            if (map.Visited.TryGetValue(instruction, out var pcs))
            {
                addresses = string.Join(",", pcs.Order().Select(pc => pc.ToString("X4")));
            }
            var row = $"{addresses}\t{instruction.ProgramOffset:X5}\t{instruction.OperandOffset:X5}\t{instruction.HighOffset:X5}\t" +
                $"{instruction.Operation}\t{instruction.Mode}\t{instruction.Operand:X4}\t{owners.GetValueOrDefault(instruction, "Unresolved")}";
            if (locations != null)
            {
                row += "\t" + locations[instruction];
            }
            return row;
        });
        var header = "CPU\tPRG\tOperandPRG\tHighPRG\tOperation\tMode\tOperand\tMethod";
        if (locations != null)
        {
            header += "\tSource";
        }
        return string.Join(Environment.NewLine, rows.Prepend(header));
    }

    private string? Operand(Instruction instruction, SortedSet<ushort> ram, bool banked, GameGuide guide)
    {
        if (instruction.Mode is AddressMode.Immediate or AddressMode.Relative or AddressMode.Implied or AddressMode.Accumulator ||
            instruction.Operation is Operation.JumpAbsolute or Operation.JumpToSubroutine)
        {
            return null;
        }
        if (instruction.Operand < 0x800)
        {
            ram.Add(instruction.Operand);
            return "Ram." + guide.RamName(instruction.Operand);
        }
        if (instruction.Mode != AddressMode.Absolute)
        {
            return null;
        }
        var store = instruction.Operation is Operation.StoreAccumulator or Operation.StoreAccumulatorAbsolute
            or Operation.StoreX or Operation.StoreY;
        var register = instruction.Operand switch
        {
            Ports.ControllerOne when store => nameof(Ports.ControllerStrobe),
            Ports.ControllerTwo when store => nameof(Ports.AudioFrameCounter),
            Ports.ControllerOne => nameof(Ports.ControllerOne),
            Ports.ControllerTwo => nameof(Ports.ControllerTwo),
            >= 0x8000 when !banked || !store => null,
            _ => portNames.GetValueOrDefault(instruction.Operand)
        };
        if (register is null)
        {
            return null;
        }
        return "Ports." + register;
    }

    private void WriteCopies(Dictionary<string, string> files, ExecutionMap map)
    {
        var video = new List<string> { "Load\tOperand\tPort\tEntry\tRegion\tOffset\tSource" };
        var patches = new List<string> { "RAM\tMatchingOffset\tOriginal\tReplacement\tEntry\tRegion\tVariant" };
        var hasVariants = map.RamCode.Keys.Any(key => key.Routine.Variant.Length != 0);
        string Variant(string value)
        {
            if (hasVariants)
            {
                return "\t" + value;
            }
            return "";
        }
        var rows = new List<string> { "RAM\tMatchingOffset\tOperation\tEntry\tVisits\tRegion\tSource" + Variant("Variant") };
        var lines = new List<string>
        {
            "    private void StepRam(RecompiledMachine machine)",
            "    {",
            "        switch (machine.ProgramCounter)",
            "        {"
        };
        var guards = new List<string>();
        var routines = map.RamCode.Keys.Select(key => key.Routine)
            .DistinctBy(copy => (copy.Start, copy.Region, copy.Instructions[copy.Start].ProgramOffset, copy.Variant))
            .OrderBy(copy => copy.Start).ThenBy(copy => copy.Region, StringComparer.Ordinal)
            .ThenBy(copy => copy.Instructions[copy.Start].ProgramOffset).ThenBy(copy => copy.Variant, StringComparer.Ordinal);
        var header = PartialHeader.Count(character => character == '\n') + 1;
        var groups = routines.GroupBy(copy => (copy.Start, copy.Region, copy.Instructions[copy.Start].ProgramOffset,
            copy.Bytes.Length, Layout: copy switch
            {
                { IsVideoTransfer: true } => copy.Variant,
                { IsFourByteRoutine: true } => $"_{copy.Bytes.Span[0]:X2}",
                _ => ""
            })).ToArray();
        if (groups.Any(group => group.Count() > 1))
        {
            guards.Add(CopyVariants);
        }
        foreach (var group in groups)
        {
            var copies = group.ToArray();
            var template = copies[0];
            var guard = $"Matches_{template.Start:X4}_{template.Region}_{group.Key.ProgramOffset:X5}";
            var condition = $"{guard}{template.Variant}(machine)";
            if (copies.Length == 1)
            {
                var bytes = string.Join(", ", template.Bytes.ToArray().Select(value => $"0x{value:X2}"));
                var check = $"machine.MatchesCopy(0x{template.Start:X4}, [{bytes}])";
                if (template.IsCalledReturn)
                {
                    check = "machine.MatchesCalledReturn()";
                }
                if (template.IsVideoTransfer)
                {
                    var loads = string.Join(", ", template.VideoLoads.ToArray().Select(pc => $"0x{pc:X4}"));
                    check = $"machine.MatchesVideoTransfer(0x{template.Start:X4}, [{bytes}], [{loads}])";
                }
                guards.Add($"    private bool {guard}{template.Variant}(RecompiledMachine machine) => {check};");
            }
            else
            {
                guard += $"_{group.Key.Length}{group.Key.Layout}";
                condition = $"{guard}.Find(machine) is {{ }} match";
                WriteVariants(guards, guard, copies);
            }
            foreach (var copy in copies)
            {
                foreach (var patch in copy.Patches)
                {
                    var code = patch.Original;
                    patches.Add($"{code.Address:X4}\t{code.ProgramOffset:X5}\t{code.Operand:X4}\t{patch.Replacement:X4}\t{copy.Start:X4}\t{copy.Region}\t{copy.Variant}");
                }
            }
            foreach (var (pc, instruction) in template.Instructions)
            {
                lines.Add($"            case 0x{pc:X4} when {condition}:");
                string? operand = null;
                var name = $"\"{template.Names[pc]}\"";
                if (template.VideoLoads.Span.Contains(pc))
                {
                    operand = $"machine.VideoBytesFrom(0x{pc:X4})[1]";
                    var port = template.Region switch
                    {
                        "RAM" => Ports.PpuData,
                        _ => template.Instructions[instruction.NextAddress].Operand
                    };
                    video.Add($"{pc:X4}\t{pc + 1:X4}\t{port:X4}\t{template.Start:X4}\t{template.Region}\t{instruction.ProgramOffset:X5}\tRecompiled/Ram.cs:{header + lines.Count + 1}");
                }
                if (copies.Length > 1)
                {
                    name = $"\"RAM_{pc:X4}_Match_{template.Region}_{instruction.ProgramOffset:X5}\" + match.Variant";
                    if (copies.Any(copy => copy.Instructions[pc].Operand != instruction.Operand))
                    {
                        var low = pc - template.Start + 1;
                        operand = instruction.Mode switch
                        {
                            AddressMode.Immediate or AddressMode.IndirectIndexed => $"match.Bytes[{low}]",
                            _ => $"(ushort)(match.Bytes[{low}] | match.Bytes[{low + 1}] << 8)"
                        };
                    }
                }
                var operation = instruction.Operation switch
                {
                    Operation.JumpIndirect => "machine.JumpThroughRam();",
                    _ => operations.Write(instruction, operand)
                };
                lines.Add($"                {operation}");
                foreach (var copy in copies)
                {
                    var visits = map.RamCode.GetValueOrDefault((copy, pc));
                    rows.Add($"{pc:X4}\t{instruction.ProgramOffset:X5}\t{instruction.Operation}\t{copy.Start:X4}\t{visits}\t{copy.Region}\tRecompiled/Ram.cs:{header + lines.Count}{Variant(copy.Variant)}");
                }
                var report = template.IsVideoTransfer switch
                {
                    true => "ReportVideoTransfer",
                    false => "ReportCopy"
                };
                lines.Add($"                machine.{report}(0x{pc:X4}, {name});");
                lines.Add("                return;");
            }
        }
        lines.Add("        }");
        lines.Add("        machine.StepRamRoutine();");
        lines.Add("    }");
        files["Recompiled/Ram.cs"] = Partial(lines.Concat(guards));
        files["ram-code.tsv"] = string.Join(Environment.NewLine, rows);
        if (groups.Any(group => group.First().IsVideoTransfer))
        {
            files["ram-video.tsv"] = string.Join(Environment.NewLine, video);
        }
        if (patches.Count > 1)
        {
            files["ram-patches.tsv"] = string.Join(Environment.NewLine, patches);
        }
        if (map.RamTraces.Count > 0)
        {
            var traces = new List<string> { "Trace\tRAM\tRegion\tMatchingOffset\tVisits\tEntry" + Variant("Variant") };
            for (var index = 0; index < map.RamTraces.Count; index++)
            {
                foreach (var ((copy, pc), visits) in map.RamTraces[index])
                {
                    traces.Add($"{index + 1}\t{pc:X4}\t{copy.Region}\t{copy.Instructions[pc].ProgramOffset:X5}\t{visits}\t{copy.Start:X4}{Variant(copy.Variant)}");
                }
            }
            files["ram-traces.tsv"] = string.Join(Environment.NewLine, traces);
        }
    }

    private void WriteVariants(List<string> guards, string guard, CopiedRoutine[] copies)
    {
        var template = copies[0];
        guards.Add($"    private readonly CopyVariants {guard} = new(0x{template.Start:X4}, [");
        foreach (var copy in copies)
        {
            if (copy.Instructions.Count != template.Instructions.Count || template.Instructions.Any(item =>
                !copy.Instructions.TryGetValue(item.Key, out var code) || item.Value != (code with { Operand = item.Value.Operand })))
            {
                throw new InvalidOperationException($"Inconsistent instruction layout for {guard}.");
            }
            guards.Add($"        (\"{copy.Variant}\", System.Convert.FromHexString(\"{Convert.ToHexString(copy.Bytes.Span)}\")),");
        }
        guards.Add("    ]);");
    }

    private const string CopyVariants = """
            private sealed class CopyVariants(ushort start, (string Variant, byte[] Bytes)[] copies)
            {
                private int previous;

                public (string Variant, byte[] Bytes)? Find(RecompiledMachine machine)
                {
                    var candidate = copies[previous];
                    if (machine.MatchesCopy(start, candidate.Bytes))
                    {
                        return candidate;
                    }
                    for (var index = 0; index < copies.Length; index++)
                    {
                        if (machine.MatchesCopy(start, copies[index].Bytes))
                        {
                            previous = index;
                            return copies[index];
                        }
                    }
                    return null;
                }
            }
        """;

    private const string PartialHeader = """
        using NesRecompiler.Runtime;

        public sealed partial class RecompiledProgram
        {
        """;

    private string Partial(IEnumerable<string> methods) => $$"""
        {{PartialHeader}}
        {{string.Join(Environment.NewLine, methods)}}
        }
        """;
}
