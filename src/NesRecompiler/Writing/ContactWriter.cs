using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteContacts(Dictionary<string, string> files)
    {
        foreach (var routine in new ContactRecovery().Discover(map))
        {
            if (routine.Body.Concat(routine.Callers).Any(site =>
                Operations.ContainsKey(site.Code) || routineBodies.ContainsKey(site.Code)))
            {
                continue;
            }
            var entry = routine.Entry;
            var key = $"Contact_{entry.Id}";
            var name = Symbol(key, key);
            var rule = $"{name}.Contact.Test";
            files[$"Rules/{name}/Contact.cs"] = $$"""
                using System;

                namespace Recovered.{{name}};

                public sealed class Contact
                {
                    public (bool WithinX, bool Hit) Test(byte x, byte y, byte otherX, byte otherY,
                        byte limitX, byte limitY)
                    {
                        var withinX = Math.Abs(x - otherX) < limitX;
                        return (withinX, withinX && Math.Abs(y - otherY) < limitY);
                    }
                }
                """;
            files[$"Recompiled/{name}/ContactAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.Contact Rule_{{entry.Id}} = new();

                    private void Call_{{entry.Id}}(RecompiledMachine machine)
                    {
                        machine.JumpToSubroutine(0x{{entry.Pc:X4}});
                        machine.RunContact(this, 0x{{entry.Pc:X4}}, 0x{{entry.Code.ProgramOffset:X5}},
                            0x{{routine.X:X4}}, 0x{{routine.Y:X4}}, 0x{{routine.OtherX:X4}}, 0x{{routine.OtherY:X4}},
                            0x{{routine.LimitX:X4}}, 0x{{routine.LimitY:X4}}, 0x{{routine.Result:X4}}, 0x{{routine.Hit:X2}},
                            Rule_{{entry.Id}}.Test, "{{rule}}");
                    }
                }
                """;
            BindCallers(name, "Contact.Test", entry, routine.Callers, routine.Body);
        }
    }
}
