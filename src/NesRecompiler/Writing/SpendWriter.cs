using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteSpending(Dictionary<string, string> files)
    {
        foreach (var update in new SpendRecovery().Discover(map))
        {
            if (update.Body.Any(site => Operations.ContainsKey(site.Code) || routineBodies.ContainsKey(site.Code)))
            {
                continue;
            }
            var entry = update.Value;
            var key = $"Spend_{entry.Id}";
            var name = Symbol(key, key);
            var rule = $"{name}.Spend.Remaining";
            var origin = $"0x{entry.Pc:X4}, 0x{entry.Code.ProgramOffset:X5}";
            var operands = $"0x{entry.Code.Operand:X2}, 0x{update.Save.Code.Operand:X2}, 0x{update.Cost.Code.Operand:X2}";
            files[$"Rules/{name}/Spend.cs"] = $$"""
                namespace Recovered.{{name}};

                public sealed partial class Spend
                {
                    public byte Remaining(byte value, byte cost)
                    {
                        var remaining = (byte)System.Math.Max(0, value - cost);
                        Adjust(value, cost, ref remaining);
                        return remaining;
                    }

                    partial void Adjust(byte value, byte cost, ref byte remaining);
                }
                """;
            files[$"Recompiled/{name}/SpendAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.Spend Rule_{{entry.Id}} = new();

                    private void Spend_{{entry.Id}}(RecompiledMachine machine)
                    {
                        machine.RunSpend(this, {{origin}}, {{operands}}, Rule_{{entry.Id}}.Remaining, "{{rule}}");
                    }
                }
                """;
            Operations.Add(entry.Code, $"Spend_{entry.Id}(machine);");
            bindings.Add((name, "Spend.Remaining", entry.Code));
            foreach (var site in update.Body)
            {
                routineBodies.Add(site.Code, rule);
            }
            Record(name, "Value", entry);
            Record(name, "Previous", update.Save);
            Record(name, "Carry", update.Carry);
            Record(name, "Cost", update.Cost);
            Record(name, "Branch", update.Branch);
            if (update.Branch.Next is { } floor)
            {
                Record(name, "Floor", floor);
            }
            Record(name, "Store", update.Store);
        }
    }
}
