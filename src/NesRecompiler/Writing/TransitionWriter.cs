using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteTransitions(Dictionary<string, string> files)
    {
        foreach (var loop in new TransitionRecovery().Discover(map))
        {
            if (loop.Body.Any(site => Operations.ContainsKey(site.Code) || routineBodies.ContainsKey(site.Code)))
            {
                continue;
            }
            var entry = loop.Entry;
            var key = $"Transition_{entry.Id}";
            var name = Symbol(key, key);
            var rule = $"{name}.Transition.Steps";
            var origin = $"0x{entry.Pc:X4}, 0x{entry.Code.ProgramOffset:X5}";
            var table = $"0x{loop.Lookup.Code.Operand:X4}";
            var count = $"0x{loop.Decrement.Code.Operand:X2}";
            files[$"Rules/{name}/Transition.cs"] = $$"""
                using System;
                using System.Collections.Generic;

                namespace Recovered.{{name}};

                public sealed partial class Transition
                {
                    public IEnumerable<byte> Steps(byte current, byte count, ReadOnlyMemory<byte> table)
                    {
                        do
                        {
                            var next = table.Span[current];
                            Adjust(current, ref next);
                            current = next;
                            yield return current;
                            count = unchecked((byte)(count - 1));
                        }
                        while (count != 0);
                    }

                    partial void Adjust(byte current, ref byte next);
                }
                """;
            files[$"Recompiled/{name}/TransitionAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.Transition Rule_{{entry.Id}} = new();

                    private void Walk_{{entry.Id}}(RecompiledMachine machine)
                    {
                        machine.RunTransitions(this, {{origin}}, {{table}}, {{count}}, Rule_{{entry.Id}}.Steps, "{{rule}}");
                    }
                }
                """;
            Operations.Add(entry.Code, $"Walk_{entry.Id}(machine);");
            bindings.Add((name, "Transition.Steps", entry.Code));
            foreach (var site in loop.Body)
            {
                routineBodies.Add(site.Code, rule);
            }
            Record(name, "Entry", entry);
            Record(name, "Lookup", loop.Lookup);
            Record(name, "Decrement", loop.Decrement);
            Record(name, "Repeat", loop.Branch);
        }
    }
}
