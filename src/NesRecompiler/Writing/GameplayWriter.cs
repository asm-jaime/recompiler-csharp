using NesRecompiler.Decoding;
using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter(ExecutionMap map, Dictionary<Instruction, string> locations,
    IReadOnlyDictionary<string, string>? names)
{
    private readonly List<string> samples = ["Decision\tFrame\tEntryX\tEntryY\tOtherX\tOtherY\tResultHex\tPossibleEffect\tIndex"];
    private readonly List<string> views = [];
    private readonly List<string> methods = [];
    public Dictionary<Instruction, string> Operations { get; } = [];
    private readonly List<(string Name, string Role, TraceSite Site)> sites = [];
    private readonly List<string> evidence = ["Decision\tRole\tCPU\tPRG\tOperandPRG\tHighPRG\tSource\tFirstSamples_Value@Frame:X:Y"];

    public void Write(Dictionary<string, string> files, string image)
    {
        if (map.Snapshots.Count == 0)
        {
            return;
        }
        foreach (var decision in new IndexedRecovery().Find(map).DistinctBy(item => item.Store.Id))
        {
            Indexed(files, decision);
        }
        foreach (var decision in new ReturnedRecovery().Find(map))
        {
            Returned(files, decision);
        }
        WriteActors(files);
        WriteHorizontalSites(files);
        WriteCellActors(files);
        WriteConditionalUpdates(files);
        WriteChanges(files);
        foreach (var (name, member, code) in bindings)
        {
            Operations[code] += $" machine.CompleteRule(0x{code.Address:X4}, 0x{code.ProgramOffset:X5}, \"{name}.{member}\");";
        }
        WriteFeedback(files);
        WriteMovements(files);
        WriteInputChoices(files);
        WriteSlotActions(files);
        WriteSlotMotion(files);
        WriteContacts(files);
        WriteTransitions(files);
        WriteArithmetic(files);
        WriteWordSums(files);
        WriteSpending(files);
        WriteDecimalAwards(files);
        WriteBoundedCounters(files);
        WriteSteering(files);
        WriteIndexedTransitions(files);
        WriteCrossings(files);
        WriteRequests(files);
        files["choices.tsv"] = string.Join(Environment.NewLine, samples);
        if (methods.Count == 0)
        {
            if (symbols.Count != 0)
            {
                WriteNames(files);
            }
            return;
        }
        WriteMod(files, image);
        files["Gameplay/Views.cs"] = "using System;\n\n" + string.Join("\n\n", views);
        files["Gameplay/Decisions.cs"] = $$"""
            public sealed class TraceExplanation
            {
            {{string.Join("\n\n", methods)}}
            }
            """;
    }

    private void Record(string name, string role, TraceSite site) => sites.Add((name, role, site));

    public void WriteEvidence(Dictionary<string, string> files)
    {
        if (map.Snapshots.Count == 0)
        {
            return;
        }
        files["branches.tsv"] = Branches();
        WriteRuleGuide(files);
        WriteRecoveryReport(files);
        foreach (var (name, role, site) in sites)
        {
            var code = site.Code;
            var samples = site.Examples.Take(8).Select(pair =>
                $"{pair.Key:X2}@{pair.Value.Frame}:{pair.Value.X:X2}:{pair.Value.Y:X2}");
            evidence.Add($"{name}\t{role}\t{site.Pc:X4}\t{code.ProgramOffset:X5}\t{code.OperandOffset:X5}\t{code.HighOffset:X5}\t{locations[code]}\t{string.Join(",", samples)}");
        }
        files["decisions.tsv"] = string.Join(Environment.NewLine, evidence);
    }

    private string Branches()
    {
        var lines = new List<string> { "CPU\tPRG\tTakenCPU\tTakenPRG\tFallthroughCPU\tFallthroughPRG\tSource" };
        foreach (var site in map.Sites.Where(site => site.Code.Mode == AddressMode.Relative))
        {
            string Targets(ushort pc)
            {
                var offsets = site.Successors.Where(next => next.Pc == pc).Select(next => next.Code.ProgramOffset.ToString("X5"));
                return string.Join(",", offsets.Order().DefaultIfEmpty("unobserved"));
            }
            lines.Add($"{site.Pc:X4}\t{site.Code.ProgramOffset:X5}\t{site.TakenPc:X4}\t{Targets(site.TakenPc)}\t" +
                $"{site.NextPc:X4}\t{Targets(site.NextPc)}\t{locations[site.Code]}");
        }
        return string.Join(Environment.NewLine, lines);
    }

    private string Observations(ReturnedDecision decision, string name)
    {
        var conditions = new List<string>();
        var groups = decision.Dispatch.Returns.GroupBy(sample =>
            (Y: Matches(decision.Y, sample.Page), X: Matches(decision.X, sample.Page)));
        foreach (var group in groups.OrderByDescending(group => group.Key))
        {
            if (group.Select(sample => sample.Result).Distinct().ToArray() is not [var result] ||
                decision.Effects.FirstOrDefault(effect => effect.Result == result) is not { } choice)
            {
                continue;
            }
            var y = group.Key.Y switch { true => "TestY(state)", _ => "!TestY(state)" };
            var x = group.Key.X switch { true => "TestX(state)", _ => "!TestX(state)" };
            var first = group.First().Frame;
            var last = group.Last().Frame;
            summary.Add($"  {group.Count()} samples with {y} and {x} all returned {choice.Name} in frames {first}..{last}.");
            summary.Add($"  Inspect with --frames {first}-{last} --break {decision.Dispatch.Code.ProgramOffset:X5} on the recorded input.");
            conditions.Add($$"""
                        if ({{y}} && {{x}})
                        {
                            return {{name}}Result.{{choice.Name}};
                        }
                """);
        }
        return string.Join("\n", conditions);
    }

    private bool Matches(AxisComparison comparison, byte[] page)
    {
        var left = page[comparison.Argument.Code.Operand];
        var right = page[comparison.Compare.Code.Operand];
        return comparison.Relation switch
        {
            "<" => left < right,
            ">=" => left >= right,
            "==" => left == right,
            "!=" => left != right,
            _ => throw new InvalidOperationException()
        };
    }

    private void Returned(Dictionary<string, string> files, ReturnedDecision decision)
    {
        var key = "ChooseAction_" + decision.Dispatch.Id;
        var name = Symbol(key, key);
        string Field(string field) => Symbol(key + "." + field, field);
        var entryX = Field("EntryX");
        var entryY = Field("EntryY");
        var otherX = Field("OtherX");
        var otherY = Field("OtherY");
        AddHook(decision.Dispatch, name, name + "Result");
        summary.Add($"{name} compares {entryX} with {otherX} and {entryY} with {otherY}.");
        summary.Add("Observed choices include " + string.Join(", ", decision.Effects.Select(effect => effect.Name)) + ".");
        foreach (var (address, field) in new[] { (decision.X.Compare.Code.Operand, otherX), (decision.Y.Compare.Code.Operand, otherY) })
        {
            foreach (var input in map.Responses.Where(input => input.Address == address && input.Differences > 0 &&
                input.Button is "Left" or "Right" or "Up" or "Down"))
            {
                summary.Add($"  {field} differs with {input.Button} from frame {input.First}. See input.tsv.");
            }
        }
        var storage = new EntryRecovery().Find(map, decision);
        var storedFields = "";
        if (storage != null)
        {
            WriteLiveActions(files, name, decision, storage);
            Record(name, "Index", storage.Index);
            Record(name, "RestoreX", storage.RestoreX);
            Record(name, "RestoreY", storage.RestoreY);
            Record(name, "SaveBackX", storage.SaveX);
            Record(name, "SaveBackY", storage.SaveY);
            summary.Add($"  Index selects stored fields copied into {entryX} and {entryY} and written back together.");
            storedFields = $$"""
                    public byte Index => ram[0x{{storage.Index.Code.Operand:X2}}];
                    public byte StoredX => ram[0x{{storage.RestoreX.Code.Operand:X4}} + Index];
                    public byte StoredY => ram[0x{{storage.RestoreY.Code.Operand:X4}} + Index];
                """;
        }
        var values = new List<string>();
        var effects = new List<string>();
        Record(name, "Call", decision.Call);
        foreach (var (axis, comparison) in new[] { ("Y", decision.Y), ("X", decision.X) })
        {
            Record(name, "Entry" + axis, comparison.Argument);
            Record(name, "Save" + axis, comparison.Saved);
            Record(name, "Other" + axis, comparison.Compare);
            Record(name, "Branch" + axis, comparison.Branch);
        }
        Record(name, "BeforeDispatch", decision.Dispatch);
        foreach (var choice in decision.Effects)
        {
            Record(name, choice.Name + "Target", choice.Destination);
            Record(name, choice.Name + "PossibleUpdate", choice.Update);
            values.Add($"    {choice.Name} = 0x{choice.Result:X2},");
            var change = choice.Update.Code.Operation switch { Operation.Increment => "+", _ => "-" };
            var field = choice.Name[^1] switch { 'X' => entryX, _ => entryY };
            effects.Add($$"""
                            case {{name}}Result.{{choice.Name}}:
                                return unchecked((byte)(state.{{field}} {{change}} 1));
                """);
        }
        views.Add($$"""
            public enum {{name}}Result : byte
            {
            {{string.Join("\n", values)}}
            }

            public readonly ref struct {{name}}State(ReadOnlySpan<byte> memory)
            {
                private readonly ReadOnlySpan<byte> ram = memory;
                public byte {{entryX}} => ram[0x{{decision.X.Argument.Code.Operand:X2}}];
                public byte {{entryY}} => ram[0x{{decision.Y.Argument.Code.Operand:X2}}];
                public byte {{otherX}} => ram[0x{{decision.X.Compare.Code.Operand:X2}}];
                public byte {{otherY}} => ram[0x{{decision.Y.Compare.Code.Operand:X2}}];
            {{storedFields}}
            }
            """);
        methods.Add($$"""
                public bool TestY({{name}}State state) => state.{{entryY}} {{decision.Y.Relation}} state.{{otherY}};

                public bool TestX({{name}}State state) => state.{{entryX}} {{decision.X.Relation}} state.{{otherX}};

                public {{name}}Result? OnlyObservedResult({{name}}State state)
                {
            {{Observations(decision, name)}}
                    return null;
                }

                public byte? PossibleUpdate({{name}}State state, {{name}}Result result)
                {
                    switch (result)
                    {
            {{string.Join("\n", effects)}}
                        default:
                            return null;
                    }
                }
            """);
        foreach (var (frame, result, page) in decision.Dispatch.Returns)
        {
            var label = decision.Effects.FirstOrDefault(choice => choice.Result == result)?.Name ?? "unknown";
            var index = storage switch { null => "", _ => page[storage.Index.Code.Operand].ToString() };
            samples.Add($"{name}\t{frame}\t{page[decision.X.Argument.Code.Operand]}\t{page[decision.Y.Argument.Code.Operand]}\t" +
                $"{page[decision.X.Compare.Code.Operand]}\t{page[decision.Y.Compare.Code.Operand]}\t{result:X2}\t{label}\t{index}");
        }
    }

    private void Indexed(Dictionary<string, string> files, IndexedDecision decision)
    {
        var key = "ChooseStep_" + decision.Store.Id;
        var name = Symbol(key, key);
        WriteIndexedStep(files, decision, name);
        string Field(string field) => Symbol(key + "." + field, field);
        var value = Field($"Value_{decision.Value:X4}");
        var target = Field($"Value_{decision.Target:X4}");
        var step = Field($"Step_{decision.Step:X4}");
        var copy = Field($"Copy_{decision.Buffer:X4}");
        AddHook(decision.Store, name, "byte", $", {name}Entry entry", ", state.At(registers[1])",
            $" && registers[1] <= {decision.Last}");
        summary.Add($"{name} sets {step} before updating {value} and writing {copy}. Entries 0..{decision.Last}.");
        Record(name, "Load", decision.Load);
        Record(name, "Compare", decision.Compare);
        Record(name, "Branch", decision.Branch);
        Record(name, "Taken", decision.Taken);
        Record(name, "Fallthrough", decision.Other);
        Record(name, "BeforeStore", decision.Store);
        Record(name, "Update", decision.Update);
        Record(name, "Copy", decision.Copy);
        Record(name, "Repeat", decision.Repeat);
        views.Add($$"""
            public readonly ref struct {{name}}State(Span<byte> memory)
            {
                private readonly Span<byte> ram = memory;
                public byte {{target}} => ram[0x{{decision.Target:X4}}];
                public {{name}}Entry At(int index) => new(ram, index);
                public void {{copy}}(int offset, byte value) => ram[0x{{decision.Buffer:X4}} + offset] = value;
            }

            public readonly ref struct {{name}}Entry(Span<byte> memory, int index)
            {
                private readonly Span<byte> ram = memory;
                public int Index => index;
                public ref byte {{value}} => ref ram[0x{{decision.Value:X4}} + index];
                public ref byte {{step}} => ref ram[0x{{decision.Step:X4}} + index];
            }
            """);
        methods.Add($$"""
                public void {{name}}({{name}}State state)
                {
                    for (int index = {{decision.Last}}; index >= 0; index--)
                    {
                        var entry = state.At(index);
                        if (entry.{{value}} {{decision.Relation}} state.{{target}})
                        {
                            entry.{{step}} = 0x{{decision.Taken.Code.Operand:X2}};
                        }
                        else
                        {
                            entry.{{step}} = 0x{{decision.Other.Code.Operand:X2}};
                        }
                        entry.{{value}} = unchecked((byte)(entry.{{value}} + entry.{{step}}));
                        state.{{copy}}(index * 4, entry.{{value}});
                    }
                }
            """);
    }
}
