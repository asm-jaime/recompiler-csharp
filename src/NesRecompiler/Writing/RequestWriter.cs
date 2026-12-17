using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteRequests(Dictionary<string, string> files)
    {
        foreach (var check in new RequestRecovery().Discover(map))
        {
            if (check.Body.Any(site => Operations.ContainsKey(site.Code) || routineBodies.ContainsKey(site.Code)))
            {
                continue;
            }
            var entry = check.Input;
            var key = $"Request_{entry.Id}";
            var name = Symbol(key, key);
            var rule = $"{name}.Request.Choose";
            var boundary = check.Boundary.Code;
            files[$"Rules/{name}/Request.cs"] = $$"""
                namespace Recovered.{{name}};

                public sealed partial class Request
                {
                    public byte Mask => 0x{{check.Mask.Code.Operand:X2}};

                    public byte? Choose(byte buttons, byte position, byte boundary)
                    {
                        if ((buttons & Mask) == 0)
                        {
                            return null;
                        }
                        byte? request = null;
                        if (position != boundary)
                        {
                            request = {{check.Value.Code.Operand}};
                        }
                        Adjust(buttons, position, boundary, ref request);
                        return request;
                    }

                    partial void Adjust(byte buttons, byte position, byte boundary, ref byte? request);
                }
                """;
            files[$"Recompiled/{name}/RequestAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.Request Rule_{{entry.Id}} = new();

                    private void Request_{{entry.Id}}(RecompiledMachine machine)
                    {
                        var rule = Rule_{{entry.Id}};
                        machine.RunRequest(this, 0x{{entry.Pc:X4}}, 0x{{entry.Code.ProgramOffset:X5}},
                            0x{{entry.Code.Operand:X2}}, 0x{{check.Mask.Code.Operand:X2}}, 0x{{check.Position.Code.Operand:X2}},
                            0x{{boundary.Opcode:X2}}, 0x{{boundary.Operand:X2}}, {{check.Value.Code.Operand}}, 0x{{check.Commit.Code.Operand:X2}},
                            rule.Mask, rule.Choose, "{{rule}}");
                    }
                }
                """;
            Operations.Add(entry.Code, $"Request_{entry.Id}(machine);");
            bindings.Add((name, "Request.Choose", entry.Code));
            foreach (var site in check.Body)
            {
                routineBodies.Add(site.Code, rule);
            }
            Record(name, "Input", entry);
            Record(name, "Mask", check.Mask);
            Record(name, "Inactive", check.Inactive);
            Record(name, "Position", check.Position);
            Record(name, "Boundary", check.Boundary);
            Record(name, "Blocked", check.Blocked);
            Record(name, "Value", check.Value);
            Record(name, "Commit", check.Commit);
        }
    }
}
