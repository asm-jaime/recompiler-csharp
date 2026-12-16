using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteCrossings(Dictionary<string, string> files)
    {
        foreach (var check in new CrossingRecovery().Discover(map))
        {
            if (check.Body.Any(site => Operations.ContainsKey(site.Code) || routineBodies.ContainsKey(site.Code)))
            {
                continue;
            }
            var entry = check.Previous;
            var key = $"Crossing_{entry.Id}";
            var name = Symbol(key, key);
            var rule = $"{name}.Crossing.FellBelow";
            files[$"Rules/{name}/Crossing.cs"] = $$"""
                namespace Recovered.{{name}};

                public sealed partial class Crossing
                {
                    public byte Limit => {{check.FirstCompare.Code.Operand}};

                    public bool FellBelow(byte previous, byte current)
                    {
                        var crossed = previous >= Limit && current < Limit;
                        Adjust(previous, current, ref crossed);
                        return crossed;
                    }

                    partial void Adjust(byte previous, byte current, ref bool crossed);
                }
                """;
            files[$"Recompiled/{name}/CrossingAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.Crossing Rule_{{entry.Id}} = new();

                    private void Crossing_{{entry.Id}}(RecompiledMachine machine)
                    {
                        var rule = Rule_{{entry.Id}};
                        machine.RunCrossing(this, 0x{{entry.Pc:X4}}, 0x{{entry.Code.ProgramOffset:X5}},
                            0x{{entry.Code.Operand:X2}}, 0x{{check.Current.Code.Operand:X2}},
                            {{check.FirstCompare.Code.Operand}}, {{check.SkipAbove.Code.Operand}},
                            rule.Limit, rule.FellBelow, "{{rule}}");
                    }
                }
                """;
            Operations.Add(entry.Code, $"Crossing_{entry.Id}(machine);");
            bindings.Add((name, "Crossing.FellBelow", entry.Code));
            foreach (var site in check.Body)
            {
                routineBodies.Add(site.Code, rule);
            }
            Record(name, "Previous", entry);
            Record(name, "FirstCompare", check.FirstCompare);
            Record(name, "SkipBelow", check.SkipBelow);
            Record(name, "Current", check.Current);
            Record(name, "SecondCompare", check.SecondCompare);
            Record(name, "SkipAbove", check.SkipAbove);
        }
    }
}
