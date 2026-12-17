using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteBoundedCounters(Dictionary<string, string> files)
    {
        foreach (var update in new BoundedCounterRecovery().Discover(map))
        {
            if (update.Body.Any(site => Operations.ContainsKey(site.Code) || routineBodies.ContainsKey(site.Code)))
            {
                continue;
            }
            var entry = update.Count;
            var key = $"BoundedCounter_{entry.Id}";
            var name = Symbol(key, key);
            var rule = $"{name}.BoundedCounter.Increment";
            files[$"Rules/{name}/BoundedCounter.cs"] = $$"""
                namespace Recovered.{{name}};

                public sealed class BoundedCounter
                {
                    public byte? Increment(byte count, byte limit)
                    {
                        if (count >= limit)
                        {
                            return null;
                        }
                        return (byte)(count + 1);
                    }
                }
                """;
            files[$"Recompiled/{name}/BoundedCounterAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.BoundedCounter Rule_{{entry.Id}} = new();

                    private void Increment_{{entry.Id}}(RecompiledMachine machine)
                    {
                        machine.RunBoundedCounter(this, 0x{{entry.Pc:X4}}, 0x{{entry.Code.ProgramOffset:X5}},
                            0x{{entry.Code.Operand:X4}}, 0x{{update.Limit.Code.Operand:X2}}, Rule_{{entry.Id}}.Increment, "{{rule}}");
                    }
                }
                """;
            Operations.Add(entry.Code, $"Increment_{entry.Id}(machine);");
            routineEntries.Add(entry.Code, entry.Pc);
            bindings.Add((name, "BoundedCounter.Increment", entry.Code));
            foreach (var site in update.Body)
            {
                routineBodies.Add(site.Code, rule);
            }
            foreach (var call in entry.Callers.OrderBy(site => site.Code.ProgramOffset).ThenBy(site => site.Pc))
            {
                Record(name, "PriorCall", call);
            }
            Record(name, "Count", entry);
            Record(name, "Limit", update.Limit);
            Record(name, "Branch", update.Branch);
            Record(name, "Carry", update.Carry);
            Record(name, "Increment", update.Increment);
            Record(name, "Store", update.Store);
            Record(name, "Exit", update.Exit);
        }
    }
}
