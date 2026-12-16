using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteArithmetic(Dictionary<string, string> files)
    {
        foreach (var update in new ArithmeticRecovery().Discover(map))
        {
            if (update.Body.Any(site => Operations.ContainsKey(site.Code) || routineBodies.ContainsKey(site.Code)))
            {
                continue;
            }
            var (kind, method, expression, subtract) = update.Subtract switch
            {
                true => ("Difference", "Subtract", "left - right", "true"),
                false => ("Sum", "Add", "left + right", "false")
            };
            var entry = update.Left;
            var key = $"{kind}_{entry.Id}";
            var name = Symbol(key, key);
            var member = $"Arithmetic.{method}";
            var rule = $"{name}.{member}";
            var origin = $"0x{entry.Pc:X4}, 0x{entry.Code.ProgramOffset:X5}";
            var operands = $"0x{entry.Code.Operand:X4}, 0x{update.Right.Code.Operand:X4}, 0x{update.Store.Code.Operand:X4}";
            files[$"Rules/{name}/Arithmetic.cs"] = $$"""
                namespace Recovered.{{name}};

                public sealed partial class Arithmetic
                {
                    public int {{method}}(byte left, byte right)
                    {
                        var result = {{expression}};
                        Adjust(left, right, ref result);
                        return result;
                    }

                    partial void Adjust(byte left, byte right, ref int result);
                }
                """;
            files[$"Recompiled/{name}/ArithmeticAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.Arithmetic Rule_{{entry.Id}} = new();

                    private void Calculate_{{entry.Id}}(RecompiledMachine machine)
                    {
                        machine.RunArithmetic(this, {{origin}}, {{operands}}, {{subtract}}, Rule_{{entry.Id}}.{{method}}, "{{rule}}");
                    }
                }
                """;
            Operations.Add(entry.Code, $"Calculate_{entry.Id}(machine);");
            bindings.Add((name, member, entry.Code));
            foreach (var site in update.Body)
            {
                routineBodies.Add(site.Code, rule);
            }
            Record(name, "Left", entry);
            Record(name, "Carry", update.Carry);
            Record(name, "Right", update.Right);
            Record(name, "Store", update.Store);
        }
    }
}
