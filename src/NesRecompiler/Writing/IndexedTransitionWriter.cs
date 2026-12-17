using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteIndexedTransitions(Dictionary<string, string> files)
    {
        foreach (var entry in map.Sites)
        {
            if (entry.Code is not { Opcode: 0xBD, Operand: >= 0x200 and <= 0x700 } ||
                entry.Pc / 8192 != (entry.Pc + 9) / 8192 ||
                map.ContiguousSite(entry, 3) is not { Code.Opcode: 0xA8 } transfer ||
                map.ContiguousSite(entry, 4) is not { Code.Opcode: 0xB9, Code.Operand: >= 0x8000 } lookup ||
                (lookup.Code.Operand & 0x1FFF) > 0x1F00 ||
                map.ContiguousSite(entry, 7) is not { Code.Opcode: 0x9D } store ||
                store.Code.Operand != entry.Code.Operand || entry.Next != transfer ||
                transfer.Next != lookup || lookup.Next != store)
            {
                continue;
            }
            TraceSite[] body = [entry, transfer, lookup, store];
            if (body.Any(site => site.Visits == 0 || site.DeviceAccesses != 0 ||
                map.Visited[site.Code].Count != 1 || Operations.ContainsKey(site.Code) ||
                routineBodies.ContainsKey(site.Code)))
            {
                continue;
            }
            var key = $"IndexedTransition_{entry.Id}";
            var name = Symbol(key, key);
            var rule = $"{name}.Transition.Next";
            files[$"Rules/{name}/Transition.cs"] = $$"""
                using System;

                namespace Recovered.{{name}};

                public sealed class Transition
                {
                    public byte Next(byte current, ReadOnlySpan<byte> table) => table[current];
                }
                """;
            files[$"Recompiled/{name}/TransitionAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.Transition Rule_{{entry.Id}} = new();

                    private void Advance_{{entry.Id}}(RecompiledMachine machine)
                    {
                        machine.RunIndexedTransition(this, 0x{{entry.Pc:X4}}, 0x{{entry.Code.ProgramOffset:X5}},
                            0x{{entry.Code.Operand:X4}}, 0x{{lookup.Code.Operand:X4}}, Rule_{{entry.Id}}.Next, "{{rule}}");
                    }
                }
                """;
            Operations.Add(entry.Code, $"Advance_{entry.Id}(machine);");
            routineEntries.Add(entry.Code, entry.Pc);
            bindings.Add((name, "Transition.Next", entry.Code));
            foreach (var site in body)
            {
                routineBodies.Add(site.Code, rule);
            }
            Record(name, "Current", entry);
            Record(name, "Index", transfer);
            Record(name, "Lookup", lookup);
            Record(name, "Store", store);
        }
    }
}
