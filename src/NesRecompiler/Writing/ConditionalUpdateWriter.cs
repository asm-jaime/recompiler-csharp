using NesRecompiler.Decoding;
using NesRecompiler.Discovery;
using Recompiler.Core;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    public AmountBindings Amounts { get; } = new();

    private void WriteConditionalUpdates(Dictionary<string, string> files)
    {
        if (map.Cartridge.HasBankedProgram)
        {
            return;
        }
        var sites = map.Sites.GroupBy(site => (uint)site.Pc)
            .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single());
        var graph = new NesEffects().Lift(sites.Values.Select(site => site.Code));
        WritePollingLoops(files, sites, graph);
        WriteCounters(files, sites, graph);
        WriteChoices(files, sites, graph);
        foreach (var update in new ConditionalUpdateRecovery().Discover(graph))
        {
            var change = sites[update.Change.Address];
            var branch = sites[update.Branch.Address];
            if (Operations.ContainsKey(change.Code) || Operations.ContainsKey(branch.Code))
            {
                continue;
            }
            var name = $"Update_{change.Id}";
            var member = $"Rule_{change.Id}";
            files[$"Rules/{name}/Update.cs"] = new ConditionalUpdateSource(update).Write(name);
            WriteUpdateAdapter(files, name, member);
            Operations.Add(branch.Code,
                $"machine.{branch.Code.Operation}(0x{branch.Code.Operand:X2}, !{member}.CanUpdateFromZeroFlag(machine.Zero));");
            var arguments = $"0x{change.Code.Opcode:X2}, 0x{change.Code.Operand:X4}";
            if (change.Code.Mode == AddressMode.AbsoluteX)
            {
                arguments += ", alwaysRead: true";
            }
            Operations.Add(change.Code, $"machine.ModifyMemory(machine.{change.Code.Mode}({arguments}), " +
                $"value => machine.ApplyUpdate({member}.Advance(value)));");
            bindings.Add((name, "CanUpdateFromZeroFlag", branch.Code));
            bindings.Add((name, "Advance", change.Code));
            if (update.Call is { } call)
            {
                Record(name, "Call", sites[call.Address]);
            }
            Record(name, "Condition", sites[update.Test.Address]);
            Record(name, "Branch", branch);
            Record(name, "Change", change);
        }
        var amounts = Amounts;
        foreach (var update in new RegisterUpdateRecovery().Discover(graph))
        {
            var change = sites[update.Change.Address];
            if (Operations.ContainsKey(change.Code))
            {
                continue;
            }
            var name = $"Update_{change.Id}";
            var member = $"Amounts.{name}";
            files[$"Rules/{name}/RegisterUpdate.cs"] = new RegisterUpdateSource(update).Write(name);
            amounts.Add(update, name);
            Operations.Add(change.Code,
                $"machine.ApplyRegisterUpdate(0x{change.Code.Opcode:X2}, 0x{change.Code.Operand:X2}, {member}.Update);");
            bindings.Add((name, "Update", change.Code));
            Record(name, "Load", sites[update.Load.Address]);
            Record(name, "Change", change);
            Record(name, "Store", sites[update.Store.Address]);
        }
        foreach (var pair in new PairedValueRecovery().Discover(graph))
        {
            var load = sites[pair.Load.Address];
            if (Operations.ContainsKey(load.Code))
            {
                continue;
            }
            var name = $"Pair_{load.Id}";
            files[$"Rules/{name}/PairedValue.cs"] = new PairedValueSource(pair).Write(name);
            amounts.Add(pair, name);
            Operations.Add(load.Code, $"machine.LoadAccumulatorImmediate(0x{load.Code.Operand:X2}, Amounts.{name}.Value);");
            bindings.Add((name, "Value", load.Code));
            Record(name, "Value", load);
            Record(name, "First", sites[pair.First.Address]);
            Record(name, "Second", sites[pair.Second.Address]);
        }
        if (amounts.Targets.Any())
        {
            files["Rules/Amounts/AmountRules.cs"] = amounts.Write();
            files["Recompiled/Amounts/AmountAdapter.cs"] = $$"""
                public sealed partial class RecompiledProgram
                {
                {{amounts.ProgramMembers()}}
                }
                """;
        }
    }

    private void WriteCounters(Dictionary<string, string> files, Dictionary<uint, TraceSite> sites, EffectGraph graph)
    {
        foreach (var loop in new CounterRecovery().Discover(graph))
        {
            var change = sites[loop.Change.Address];
            var branch = sites[loop.Branch.Address];
            if (Operations.ContainsKey(change.Code) || Operations.ContainsKey(branch.Code))
            {
                continue;
            }
            var name = $"Counter_{change.Id}";
            var member = $"Rule_{change.Id}";
            files[$"Rules/{name}/Counter.cs"] = new CounterSource(loop).Write(name);
            WriteUpdateAdapter(files, name, member);
            Operations.Add(change.Code,
                $"machine.Load{loop.Change.Register}({member}.Update(machine.ReadCounter(0x{change.Code.Opcode:X2})));");
            Operations.Add(branch.Code, $"machine.BranchIfNotEqual(0x{branch.Code.Operand:X2}, {member}.Repeat(machine.Zero));");
            bindings.Add((name, "Update", change.Code));
            bindings.Add((name, "Repeat", branch.Code));
            Record(name, "Change", change);
            Record(name, "Branch", branch);
        }
    }

    private void WritePollingLoops(Dictionary<string, string> files, Dictionary<uint, TraceSite> sites, EffectGraph graph)
    {
        foreach (var loop in new PollingRecovery().Discover(graph))
        {
            var read = sites[loop.Read.Address];
            var branch = sites[loop.Branch.Address];
            if (Operations.ContainsKey(branch.Code) || loop.Test != null && Operations.ContainsKey(sites[loop.Test.Address].Code))
            {
                continue;
            }
            var name = $"Poll_{read.Id}";
            var member = $"Rule_{read.Id}";
            files[$"Rules/{name}/Poll.cs"] = new PollingSource(loop).Write(name);
            WriteUpdateAdapter(files, name, member);
            Record(name, "Read", read);
            if (loop.Test is { } check)
            {
                var test = sites[check.Address];
                Operations.Add(test.Code, $"machine.And(machine.Immediate(0x29, 0x{test.Code.Operand:X2}, checked((byte)(1 << {member}.Bit))));");
                bindings.Add((name, "Bit", test.Code));
                Record(name, "Bit", test);
            }
            Operations.Add(branch.Code,
                $"machine.{branch.Code.Operation}(0x{branch.Code.Operand:X2}, {member}.KeepWaiting(machine.Zero));");
            bindings.Add((name, "KeepWaiting", branch.Code));
            Record(name, "Branch", branch);
        }
    }

    private void WriteChoices(Dictionary<string, string> files, Dictionary<uint, TraceSite> sites, EffectGraph graph)
    {
        foreach (var choice in new ChoiceRecovery().Discover(graph))
        {
            var branch = sites[choice.Branch.Address];
            var zero = sites[choice.WhenZero.Address];
            var nonzero = sites[choice.WhenNonzero.Address];
            if (Operations.ContainsKey(branch.Code) || Operations.ContainsKey(zero.Code) || Operations.ContainsKey(nonzero.Code))
            {
                continue;
            }
            var name = $"Choice_{branch.Id}";
            var member = $"Rule_{branch.Id}";
            files[$"Rules/{name}/Choice.cs"] = new ChoiceSource(choice).Write(name);
            WriteUpdateAdapter(files, name, member);
            var condition = $"{member}.UseZeroValue(machine.Zero)";
            if (choice.Branch.Kind == EffectKind.BranchIfNotZero)
            {
                condition = "!" + condition;
            }
            Operations.Add(branch.Code, $"machine.{branch.Code.Operation}(0x{branch.Code.Operand:X2}, {condition});");
            bindings.Add((name, "UseZeroValue", branch.Code));
            Record(name, "Branch", branch);
            foreach (var (site, property) in new[] { (zero, "WhenZero"), (nonzero, "WhenNonzero") })
            {
                Operations.Add(site.Code, $"machine.LoadAccumulatorImmediate(0x{site.Code.Operand:X2}, {member}.{property});");
                bindings.Add((name, property, site.Code));
                Record(name, property, site);
            }
            Record(name, "Store", sites[choice.Store.Address]);
        }
    }

    private void WriteUpdateAdapter(Dictionary<string, string> files, string name, string member)
    {
        files[$"Recompiled/{name}/UpdateAdapter.cs"] = $$"""
            public sealed partial class RecompiledProgram
            {
                private readonly Recovered.{{name}} {{member}} = new();
            }
            """;
    }
}
