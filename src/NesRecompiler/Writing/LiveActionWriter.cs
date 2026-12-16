using NesRecompiler.Discovery;
using Recompiler.Core;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private readonly List<string> actionSites = [];

    private void WriteActionSite(Dictionary<string, string> files, string name, ReturnedDecision decision, EntryStorage storage)
    {
        if (decision.Effects.Where(effect => effect.Name == "DecreaseX").ToArray() is not [var left] ||
            decision.Effects.Where(effect => effect.Name == "IncreaseX").ToArray() is not [var right])
        {
            return;
        }
        var target = $"horizontal-action.ram-{storage.SaveX.Code.Operand:X}-{storage.SaveY.Code.Operand:X}/1";
        modEdits[name] = $"Modifier.ChooseAction can replace a returned horizontal action before dispatch. Use {target}.";
        actionSites.Add($$"""
                    new("{{target}}", 0x{{decision.Dispatch.Code.ProgramOffset:X}}, 0x{{decision.Dispatch.Pc:X4}},
                        0x{{storage.Index.Code.Operand:X}}, 0x{{decision.X.Argument.Code.Operand:X}}, 0x{{decision.Y.Argument.Code.Operand:X}},
                        0x{{decision.X.Compare.Code.Operand:X}}, 0x{{decision.Y.Compare.Code.Operand:X}}, {{left.Result}}, {{right.Result}}),
            """);
        summary.Add($"Typed Replace target {target} can change {name} between DecreaseX and IncreaseX.");
        files["Recompiled/ActionSites.cs"] = $$"""
            using NesRecompiler.Runtime;

            public sealed partial class RecompiledProgram
            {
                public ActionSite[] ActionSites =>
                [
            {{string.Join("\n", actionSites)}}
                ];
            }
            """;
    }

    private void WriteLiveActions(Dictionary<string, string> files, string name, ReturnedDecision decision, EntryStorage storage)
    {
        var comparisons = new[] { (Axis: "X", Site: decision.X), (Axis: "Y", Site: decision.Y) };
        if (map.Cartridge.HasBankedProgram || storage.SaveY.Next is not { } complete ||
            decision.X.Compare == decision.Y.Compare ||
            comparisons.Any(pair => Operations.ContainsKey(pair.Site.Compare.Code) ||
                Operations.ContainsKey(pair.Site.Branch.Code)))
        {
            return;
        }
        WriteActionSite(files, name, decision, storage);
        var slots = decision.Dispatch.Returns.Select(sample => sample.Page[storage.Index.Code.Operand]).Distinct();
        var positions = slots.Select(slot => new Coordinates(slot,
            [storage.SaveX.Code.Operand + slot], [storage.SaveY.Code.Operand + slot]));
        var other = new Coordinates(null, [decision.X.Compare.Code.Operand], [decision.Y.Compare.Code.Operand]);
        WriteControllerEvidence(files, name, ProbeSubjects.SlotsAndOther, positions.Append(other));
        var rule = new ActionRuleSource(name, Relation(decision.X.Branch.Code), Relation(decision.Y.Branch.Code));
        files[$"Rules/{name}/ActionRule.cs"] = rule.Write(decision.Effects.Select(effect => effect.Name));
        WriteActionMotion(files, name, storage, decision, rule);
        WriteActionRoster(files, name, storage, rule);
        if (files.ContainsKey($"Rules/{name}/ActionOrder.cs"))
        {
            WriteActionDrawing(files, name, storage, decision);
        }
        var member = $"Action_{name}";
        files[$"Recompiled/{name}/ActionAdapter.cs"] = $$"""
            public sealed partial class RecompiledProgram
            {
                private readonly Recovered.{{name}}.ActionRule {{member}} = new();
            }
            """;
        foreach (var (axis, site) in comparisons)
        {
            var branch = site.Branch.Code;
            Operations.Add(site.Compare.Code, $"machine.CompareYForBranch({Read(site.Compare.Code)});");
            Operations.Add(branch, $"machine.BranchOnComparison(0x{branch.Opcode:X2}, 0x{branch.Operand:X2}, {member}.Test{axis});");
            bindings.Add((name, "ActionRule.Test" + axis, branch));
        }
        var hooks = new[] { decision.Dispatch, storage.Index, storage.SaveX, storage.SaveY, complete }
            .Select(site => site.Code.ProgramOffset).Distinct().Select(offset =>
                $"        console.BeforeInstruction(0x{offset:X5}, Observe);");
        var actions = decision.Effects.Select(effect => $"            {effect.Result} => ActionKind.{effect.Name},");
        files[$"Recompiled/{name}/LiveActions.cs"] = $$"""
            using System;
            using NesRecompiler.Runtime;

            namespace Recovered.{{name}};

            public sealed partial class LiveActions
            {
                public event Action<Decision>? Returned;
                public event Action<Decision, Position>? Saved;
                private Decision? pending;
                private bool savingX;
                private bool savingY;

                partial void WatchMotion(DendyConsole console);
                partial void BeginMotion(Decision choice, ReadOnlySpan<byte> ram);
                partial void ResetMotion();

                public LiveActions(DendyConsole console)
                {
            {{string.Join("\n", hooks)}}
                    WatchMotion(console);
                }

                private void Observe(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
                {
                    var slot = ram[0x{{storage.Index.Code.Operand:X2}}];
                    if (pc == 0x{{storage.Index.Pc:X4}})
                    {
                        pending = null;
                        ResetMotion();
                    }
                    if (pc == 0x{{decision.Dispatch.Pc:X4}})
                    {
                        var entry = new Position(ram[0x{{decision.X.Argument.Code.Operand:X2}}], ram[0x{{decision.Y.Argument.Code.Operand:X2}}]);
                        var other = new Position(ram[0x{{decision.X.Compare.Code.Operand:X2}}], ram[0x{{decision.Y.Compare.Code.Operand:X2}}]);
                        var action = registers[0] switch
                        {
            {{string.Join("\n", actions)}}
                            _ => ActionKind.Unknown
                        };
                        var choice = new Decision(slot, entry, other, action);
                        savingX = false;
                        savingY = false;
                        pending = choice;
                        BeginMotion(choice, ram);
                        Returned?.Invoke(choice);
                        return;
                    }
                    if (pending is not { } decision || decision.Slot != slot || registers[1] != slot)
                    {
                        return;
                    }
                    if (pc == 0x{{storage.SaveX.Pc:X4}})
                    {
                        savingX = true;
                    }
                    if (pc == 0x{{storage.SaveY.Pc:X4}})
                    {
                        savingY = savingX;
                    }
                    if (pc == 0x{{complete.Pc:X4}} && savingY)
                    {
                        pending = null;
                        var stored = new Position(ram[0x{{storage.SaveX.Code.Operand:X4}} + slot], ram[0x{{storage.SaveY.Code.Operand:X4}} + slot]);
                        Saved?.Invoke(decision, stored);
                    }
                }
            }
            """;
        Record(name, "Saved", complete);
        summary.Add($"Follow Recompiled/{name}/LiveActions.cs from Returned to Saved. See Rules/README.txt for timed comparisons.");
    }
}
