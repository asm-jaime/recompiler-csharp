using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteSlotActions(Dictionary<string, string> files)
    {
        var rows = new List<string> { "Trace\tCPU\tPRG\tVisits\tEntry" };
        for (var index = 0; index < map.SlotActionTraces.Count; index++)
        {
            foreach (var routine in map.SlotActionTraces[index])
            {
                foreach (var site in routine.Body.Concat(routine.Tail))
                {
                    rows.Add($"{index + 1}\t{site.Pc:X4}\t{site.Code.ProgramOffset:X5}\t{site.Visits}\t{routine.Entry.Id}");
                }
            }
        }
        if (rows.Count > 1)
        {
            files["action-traces.tsv"] = string.Join(Environment.NewLine, rows);
        }
        foreach (var routine in new SlotActionRecovery().Discover(map))
        {
            if (routine.Body.Concat(routine.Callers).Any(site =>
                Operations.ContainsKey(site.Code) || routineBodies.ContainsKey(site.Code)))
            {
                continue;
            }
            var entry = routine.Entry;
            var key = $"Action_{entry.Id}";
            var name = Symbol(key, key);
            var rule = $"{name}.SlotAction.Start";
            files[$"Rules/{name}/SlotAction.cs"] = $$"""
                namespace Recovered.{{name}};

                public sealed class SlotAction
                {
                    public (bool Second, byte State, byte X, byte Y)? Start(bool requested, byte first,
                        byte second, byte x, byte y)
                    {
                        const byte free = {{routine.Free}};
                        if (!requested || (first != free && second != free))
                        {
                            return null;
                        }
                        var useSecond = first != free;
                        var startX = unchecked((byte)(x + {{routine.Right}}));
                        var startY = unchecked((byte)(y - {{routine.Up}}));
                        return (useSecond, {{routine.Active}}, startX, startY);
                    }
                }
                """;
            files[$"Recompiled/{name}/SlotActionAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.SlotAction Rule_{{entry.Id}} = new();

                    private void Call_{{entry.Id}}(RecompiledMachine machine)
                    {
                        machine.JumpToSubroutine(0x{{entry.Pc:X4}});
                        var layout = new SlotActionLayout(0x{{entry.Code.Operand:X4}}, 0x{{routine.State:X4}},
                            0x{{routine.X:X4}}, 0x{{routine.Y:X4}}, 0x{{routine.Reset:X4}}, {{routine.Stride}},
                            {{routine.Free}}, {{routine.Active}}, {{routine.Right}}, {{routine.Up}});
                        machine.RunSlotAction(this, 0x{{entry.Pc:X4}}, 0x{{entry.Code.ProgramOffset:X5}},
                            layout, Rule_{{entry.Id}}.Start, "{{rule}}");
                    }
                }
                """;
            BindCallers(name, "SlotAction.Start", entry, routine.Callers, routine.Body);
        }
    }
}
