using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteSlotMotion(Dictionary<string, string> files)
    {
        foreach (var routine in new SlotMotionRecovery().Discover(map))
        {
            if (routine.Body.Concat(routine.Callers).Any(site =>
                Operations.ContainsKey(site.Code) || routineBodies.ContainsKey(site.Code)))
            {
                continue;
            }
            var entry = routine.Entry;
            var key = $"Motion_{entry.Id}";
            var name = Symbol(key, key);
            var rule = $"{name}.SlotMotion.Advance";
            files[$"Rules/{name}/SlotMotion.cs"] = $$"""
                using System;

                namespace Recovered.{{name}};

                public sealed class SlotMotion
                {
                    public const int SlotCount = {{routine.End / routine.Stride - 1}};

                    public (byte Counter, bool Moved) Advance(byte counter, Span<(byte Y, byte Age, byte? State)> slots,
                        ReadOnlySpan<byte> table)
                    {
                        var next = unchecked((byte)(counter + 1));
                        if (next < {{routine.Interval}})
                        {
                            return (next, false);
                        }
                        if (slots.Length != SlotCount || table.Length != 256)
                        {
                            throw new ArgumentException("Supply all slots and 256 table bytes.");
                        }
                        foreach (ref var slot in slots)
                        {
                            slot.Y = unchecked((byte)(slot.Y - {{routine.Rise}} + table[slot.Age]));
                            slot.Age = unchecked((byte)(slot.Age + 1));
                            slot.State = null;
                            if (slot.Age == {{routine.Duration}})
                            {
                                slot.State = {{routine.Free}};
                            }
                        }
                        return (0, true);
                    }
                }
                """;
            files[$"Recompiled/{name}/SlotMotionAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.SlotMotion Rule_{{entry.Id}} = new();

                    private void Call_{{entry.Id}}(RecompiledMachine machine)
                    {
                        machine.JumpToSubroutine(0x{{entry.Pc:X4}});
                        var layout = new SlotMotionLayout(0x{{entry.Code.Operand:X4}}, 0x{{routine.Position:X4}},
                            0x{{routine.Age:X4}}, 0x{{routine.State:X4}}, 0x{{routine.Table:X4}}, {{routine.Interval}},
                            {{routine.Stride}}, {{routine.End}}, {{routine.Rise}}, {{routine.Duration}}, {{routine.Free}});
                        machine.RunSlotMotion(this, 0x{{entry.Pc:X4}}, 0x{{entry.Code.ProgramOffset:X5}},
                            layout, Rule_{{entry.Id}}.Advance, "{{rule}}");
                    }
                }
                """;
            BindCallers(name, "SlotMotion.Advance", entry, routine.Callers, routine.Body);
        }
    }
}
