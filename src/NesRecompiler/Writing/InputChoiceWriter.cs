using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteInputChoices(Dictionary<string, string> files)
    {
        foreach (var routine in new InputChoiceRecovery().Discover(map))
        {
            if (routine.Body.Concat(routine.Callers).Any(site =>
                Operations.ContainsKey(site.Code) || routineBodies.ContainsKey(site.Code)))
            {
                continue;
            }
            var entry = routine.Entry;
            var key = $"Input_{entry.Id}";
            var name = Symbol(key, key);
            var rule = $"{name}.InputChoice.Select";
            files[$"Rules/{name}/InputChoice.cs"] = $$"""
                namespace Recovered.{{name}};

                public sealed class InputChoice
                {
                    public (bool First, bool Second, bool? Action) Select(byte buttons, byte firstMask,
                        byte secondMask, bool previousSecond, bool latched)
                    {
                        var first = !previousSecond && (buttons & firstMask) != 0;
                        var second = !first && (buttons & secondMask) != 0;
                        if ((buttons & 0x{{routine.ActionMask:X2}}) == 0)
                        {
                            return (first, second, false);
                        }
                        if (latched)
                        {
                            return (first, second, null);
                        }
                        return (first, second, true);
                    }
                }
                """;
            files[$"Recompiled/{name}/InputChoiceAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.InputChoice Rule_{{entry.Id}} = new();

                    private void Call_{{entry.Id}}(RecompiledMachine machine)
                    {
                        machine.JumpToSubroutine(0x{{entry.Pc:X4}});
                        machine.RunInputChoice(this, 0x{{entry.Pc:X4}}, 0x{{entry.Code.ProgramOffset:X5}},
                            0x{{routine.Buttons:X4}}, 0x{{routine.FirstMask:X4}}, 0x{{routine.SecondMask:X4}},
                            0x{{routine.First:X4}}, 0x{{routine.Second:X4}}, 0x{{routine.Latch:X4}}, 0x{{routine.Action:X4}},
                            0x{{routine.ActionMask:X2}}, Rule_{{entry.Id}}.Select, "{{rule}}");
                    }
                }
                """;
            BindCallers(name, "InputChoice.Select", entry, routine.Callers, routine.Body);
        }
    }

    private void BindCallers(string name, string member, TraceSite entry, TraceSite[] callers, TraceSite[] body)
    {
        var rule = $"{name}.{member}";
        foreach (var caller in callers)
        {
            Operations.TryAdd(caller.Code, $"Call_{entry.Id}(machine);");
            Record(name, "Caller", caller);
        }
        var operation = entry.Code.Opcode switch
        {
            0xA9 => $"machine.LoadAccumulatorImmediate(0x{entry.Code.Operand:X2});",
            0xAC => $"machine.LoadY(machine.ReadOperand(machine.Absolute(0xAC, 0x{entry.Code.Operand:X4})));",
            0xAD => $"machine.LoadAccumulatorAbsolute(0x{entry.Code.Operand:X4});",
            0xEE => $"machine.ModifyMemory(machine.Absolute(0xEE, 0x{entry.Code.Operand:X4}), machine.Increment);",
            _ => throw new InvalidOperationException()
        };
        Operations.Add(entry.Code, $"machine.ReportTimedEntry(this, 0x{entry.Code.ProgramOffset:X5}, \"{rule}\"); {operation}");
        routineEntries.Add(entry.Code, entry.Pc);
        bindings.Add((name, member, entry.Code));
        foreach (var site in body)
        {
            StaticSites.Add(site.Code);
            routineBodies.Add(site.Code, rule);
            Record(name, site.Code.Operation.ToString(), site);
        }
    }
}
