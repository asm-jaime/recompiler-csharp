using NesRecompiler.Decoding;
using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private readonly Dictionary<Instruction, ushort> routineEntries = [];
    private readonly Dictionary<Instruction, string> routineBodies = [];

    private void WriteFeedback(Dictionary<string, string> files)
    {
        foreach (var routine in new FeedbackRecovery().Discover(map))
        {
            if (routine.Body.Any(site => Operations.ContainsKey(site.Code)) ||
                routine.Callers.Any(site => Operations.ContainsKey(site.Code)))
            {
                continue;
            }
            var entry = routine.Load;
            var key = $"Feedback_{entry.Id}";
            var name = Symbol(key, key);
            var mask = $"0x{routine.Feedback.Code.Operand:X2}";
            var field = $"0x{entry.Code.Operand:X2}";
            var rule = $"{name}.Feedback.Advance";
            var origin = $"0x{entry.Pc:X4}, 0x{entry.Code.ProgramOffset:X5}";
            files[$"Rules/{name}/Feedback.cs"] = $$"""
                namespace Recovered.{{name}};

                public sealed partial class Feedback
                {
                    public byte Advance(byte state)
                    {
                        var next = unchecked((byte)(state << 1));
                        if ((state & 0x80) != 0)
                        {
                            next ^= {{mask}};
                        }
                        Adjust(state, ref next);
                        return next;
                    }

                    partial void Adjust(byte state, ref byte next);
                }
                """;
            files[$"Recompiled/{name}/FeedbackAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.Feedback Rule_{{entry.Id}} = new();

                    private void Call_{{entry.Id}}(RecompiledMachine machine)
                    {
                        machine.JumpToSubroutine(0x{{entry.Pc:X4}});
                        machine.RunFeedback(this, {{origin}}, {{field}}, {{mask}}, Rule_{{entry.Id}}.Advance, "{{rule}}");
                    }
                }
                """;
            foreach (var caller in routine.Callers)
            {
                Operations.TryAdd(caller.Code, $"Call_{entry.Id}(machine);");
                Record(name, "Caller", caller);
            }
            Operations.Add(entry.Code, $"machine.ReportTimedEntry(this, 0x{entry.Code.ProgramOffset:X5}, \"{rule}\"); " +
                $"machine.LoadAccumulator(machine.ReadOperand(machine.ZeroPage(0xA5, {field})));");
            routineEntries.Add(entry.Code, entry.Pc);
            bindings.Add((name, "Feedback.Advance", entry.Code));
            foreach (var site in routine.Body)
            {
                routineBodies.Add(site.Code, rule);
                Record(name, site.Code.Operation.ToString(), site);
            }
        }
    }
}
