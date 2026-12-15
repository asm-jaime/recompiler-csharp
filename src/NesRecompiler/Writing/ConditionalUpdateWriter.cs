using NesRecompiler.Decoding;
using Recompiler.Core;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteConditionalUpdates(Dictionary<string, string> files)
    {
        if (map.Cartridge.UsesMmc3)
        {
            return;
        }
        var sites = map.Sites.GroupBy(site => (uint)site.Pc)
            .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single());
        var graph = new NesEffects().Lift(sites.Values.Select(site => site.Code));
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
            files[$"Recompiled/{name}/UpdateAdapter.cs"] = $$"""
                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}} {{member}} = new();
                }
                """;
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
    }
}
