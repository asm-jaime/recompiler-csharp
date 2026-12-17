using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private readonly Dictionary<string, MovementBoundary> movementBoundaries = [];

    private IEnumerable<MovementRoutine> Movements(Dictionary<string, string> files)
    {
        var recovery = new MovementRecovery();
        foreach (var routine in recovery.Discover(map))
        {
            yield return routine;
        }
        if (map.MovementTraces.Count == 0)
        {
            yield break;
        }
        var primary = map.Sites.ToDictionary(site => (site.Code, site.Pc));
        var rows = new List<string> { "Trace\tCPU\tPRG\tVisits\tEntry" };
        for (var index = 0; index < map.MovementTraces.Count; index++)
        {
            foreach (var routine in map.MovementTraces[index])
            {
                foreach (var site in routine.Callers.Concat(routine.Body))
                {
                    rows.Add($"{index + 1}\t{site.Pc:X4}\t{site.Code.ProgramOffset:X5}\t{site.Visits}\t{routine.Entry.Id}");
                }
                if (!primary.TryGetValue((routine.Entry.Code, routine.Entry.Pc), out var entry) ||
                    routine.Body.Any(site => map.Visited.TryGetValue(site.Code, out var addresses) &&
                        (addresses.Count != 1 || !addresses.Contains(site.Pc))))
                {
                    continue;
                }
                var callers = recovery.Callers(entry).Where(caller =>
                    routine.Callers.Any(other => other.Code == caller.Code && other.Pc == caller.Pc)).ToArray();
                if (callers.Length != 0)
                {
                    yield return routine with { Callers = callers };
                }
            }
        }
        files["movement-traces.tsv"] = string.Join(Environment.NewLine, rows);
    }

    private void WriteMovements(Dictionary<string, string> files)
    {
        foreach (var routine in Movements(files))
        {
            if (routine.Body.Concat(routine.Callers).Any(site =>
                Operations.ContainsKey(site.Code) || routineBodies.ContainsKey(site.Code)))
            {
                continue;
            }
            var entry = routine.Entry;
            var key = $"Movement_{entry.Id}";
            var name = Symbol(key, key);
            var rule = $"{name}.Movement.Move";
            var (comparison, step, shift, increasing) = routine.Increasing switch
            {
                true => ("<", "+", "-", "true"),
                false => (">=", "-", "+", "false")
            };
            movementBoundaries.Add(name, routine.Boundary);
            var method = routine.Boundary switch
            {
                StopAtBoundary => $$"""
                        public byte? Move(byte position)
                        {
                            if (position {{comparison}} {{routine.Limit}})
                            {
                                var next = unchecked((byte)(position {{step}} 1));
                                AdjustStep(position, ref next);
                                return next;
                            }
                            return null;
                        }
                    """,
                ChangeOffset => $$"""
                        public (byte? Position, byte Offset) Move(byte position, byte offset)
                        {
                            if (position {{comparison}} {{routine.Limit}})
                            {
                                var next = unchecked((byte)(position {{step}} 1));
                                AdjustStep(position, ref next);
                                return (next, offset);
                            }
                            var shifted = unchecked((byte)(offset {{step}} 1));
                            AdjustOffset(offset, ref shifted);
                            return (null, shifted);
                        }

                        partial void AdjustOffset(byte offset, ref byte shifted);
                    """,
                ShiftObjects objects => ObjectMovement((objects.End - objects.First) / objects.Stride,
                    comparison, routine.Limit, step, shift),
                _ => throw new InvalidOperationException()
            };
            files[$"Rules/{name}/Movement.cs"] = $$"""
                using System;

                namespace Recovered.{{name}};

                public sealed partial class Movement
                {
                {{method}}

                    partial void AdjustStep(byte position, ref byte next);
                }
                """;
            var (adapter, arguments) = routine.Boundary switch
            {
                StopAtBoundary => ("RunBoundaryStep", $"null, (position, _) => (Rule_{entry.Id}.Move(position), 0)"),
                ChangeOffset offset => ("RunBoundaryStep", $"0x{offset.Update.Code.Operand:X4}, Rule_{entry.Id}.Move"),
                ShiftObjects objects => ("RunMovement", $"{objects.First}, {objects.Stride}, {objects.End}, Rule_{entry.Id}.Move"),
                _ => throw new InvalidOperationException()
            };
            files[$"Recompiled/{name}/MovementAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.Movement Rule_{{entry.Id}} = new();

                    private void Call_{{entry.Id}}(RecompiledMachine machine)
                    {
                        machine.JumpToSubroutine(0x{{entry.Pc:X4}});
                        machine.{{adapter}}(this, 0x{{entry.Pc:X4}}, 0x{{entry.Code.ProgramOffset:X5}}, 0x{{entry.Code.Operand:X4}}, 0x{{routine.Position:X4}},
                            {{routine.Limit}}, {{increasing}}, {{arguments}}, "{{rule}}");
                    }
                }
                """;
            foreach (var caller in routine.Callers)
            {
                Operations.TryAdd(caller.Code, $"Call_{entry.Id}(machine);");
                Record(name, "Caller", caller);
            }
            Operations.Add(entry.Code, $"machine.ReportTimedEntry(this, 0x{entry.Code.ProgramOffset:X5}, \"{rule}\"); " +
                $"machine.LoadAccumulatorAbsolute(0x{entry.Code.Operand:X4});");
            routineEntries.Add(entry.Code, entry.Pc);
            bindings.Add((name, "Movement.Move", entry.Code));
            foreach (var site in routine.Body)
            {
                StaticSites.Add(site.Code);
                routineBodies.Add(site.Code, rule);
                Record(name, site.Code.Operation.ToString(), site);
            }
        }
    }

    private string ObjectMovement(int count, string comparison, ushort limit, string step, string shift) => $$"""
            public const int ObjectCount = {{count}};

            public byte? Move(byte position, Span<byte> objects)
            {
                if (position {{comparison}} {{limit}})
                {
                    var next = unchecked((byte)(position {{step}} 1));
                    AdjustStep(position, ref next);
                    return next;
                }
                if (objects.Length != ObjectCount)
                {
                    throw new ArgumentException("Expected {{count}} object positions.", nameof(objects));
                }
                for (var index = 0; index < objects.Length; index++)
                {
                    objects[index] = unchecked((byte)(objects[index] {{shift}} 1));
                }
                return null;
            }
        """;
}
