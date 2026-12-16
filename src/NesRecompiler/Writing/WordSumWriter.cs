using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteWordSums(Dictionary<string, string> files)
    {
        foreach (var update in new WordSumRecovery().Discover(map))
        {
            if (update.Body.Any(site => Operations.ContainsKey(site.Code) || routineBodies.ContainsKey(site.Code)))
            {
                continue;
            }
            var entry = update.Value;
            var key = $"WordSum_{entry.Id}";
            var name = Symbol(key, key);
            var rule = $"{name}.WordSum.Add";
            var origin = $"0x{entry.Pc:X4}, 0x{entry.Code.ProgramOffset:X5}";
            var operands = $"0x{entry.Code.Operand:X2}, 0x{update.Amount.Code.Operand:X2}";
            files[$"Rules/{name}/WordSum.cs"] = $$"""
                namespace Recovered.{{name}};

                public sealed partial class WordSum
                {
                    public int Add(ushort value, ushort amount)
                    {
                        var result = value + amount;
                        Adjust(value, amount, ref result);
                        return result;
                    }

                    partial void Adjust(ushort value, ushort amount, ref int result);
                }
                """;
            files[$"Recompiled/{name}/WordSumAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.WordSum Rule_{{entry.Id}} = new();

                    private void AddWord_{{entry.Id}}(RecompiledMachine machine)
                    {
                        machine.RunWordSum(this, {{origin}}, {{operands}}, Rule_{{entry.Id}}.Add, "{{rule}}");
                    }
                }
                """;
            Operations.Add(entry.Code, $"AddWord_{entry.Id}(machine);");
            bindings.Add((name, "WordSum.Add", entry.Code));
            foreach (var site in update.Body)
            {
                routineBodies.Add(site.Code, rule);
            }
            Record(name, "Value", entry);
            Record(name, "Carry", update.Carry);
            Record(name, "Amount", update.Amount);
            Record(name, "Store", update.Store);
            Record(name, "HighValue", update.HighValue);
            Record(name, "HighAmount", update.HighAmount);
            Record(name, "HighStore", update.HighStore);
        }
    }
}
