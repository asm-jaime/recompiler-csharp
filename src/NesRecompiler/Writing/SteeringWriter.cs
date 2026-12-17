using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteSteering(Dictionary<string, string> files)
    {
        foreach (var update in new SteeringRecovery().Discover(map))
        {
            if (update.Body.Any(item => Operations.ContainsKey(item.Site.Code) || routineBodies.ContainsKey(item.Site.Code)))
            {
                continue;
            }
            var entry = update.Entry;
            var key = $"Steering_{entry.Id}";
            var name = Symbol(key, key);
            var rule = $"{name}.Steering.Turn";
            files[$"Rules/{name}/Steering.cs"] = $$"""
                namespace Recovered.{{name}};

                public sealed class Steering
                {
                    public int Direction(byte buttons)
                    {
                        if ((buttons & 0x{{update.Left:X2}}) != 0)
                        {
                            return -1;
                        }
                        if ((buttons & 0x{{update.Right:X2}}) != 0)
                        {
                            return 1;
                        }
                        return 0;
                    }

                    public (byte Intermediate, byte Heading) Turn(byte heading, int direction)
                    {
                        const int step = 1;
                        var intermediate = unchecked((byte)(heading + direction * step));
                        return (intermediate, Wrap(intermediate));
                    }

                    public byte Wrap(byte heading) => (byte)(heading & 0x{{update.Mask:X2}});
                }
                """;
            files[$"Recompiled/{name}/SteeringAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.Steering Rule_{{entry.Id}} = new();

                    private void Turn_{{entry.Id}}(RecompiledMachine machine)
                    {
                        var steering = Rule_{{entry.Id}};
                        var layout = new SteeringLayout(0x{{entry.Code.Operand:X4}}, 0x{{update.Heading:X4}},
                            0x{{update.Left:X2}}, 0x{{update.Right:X2}}, 0x{{update.Mask:X2}});
                        machine.RunSteering(this, 0x{{entry.Pc:X4}}, 0x{{entry.Code.ProgramOffset:X5}},
                            layout, steering.Direction, steering.Turn, steering.Wrap, "{{rule}}");
                    }
                }
                """;
            Operations.Add(entry.Code, $"Turn_{entry.Id}(machine);");
            routineEntries.Add(entry.Code, entry.Pc);
            bindings.Add((name, "Steering.Turn", entry.Code));
            foreach (var (role, site) in update.Body)
            {
                routineBodies.Add(site.Code, rule);
                Record(name, role, site);
            }
            Record(name, "Exit", update.Exit);
        }
    }
}
