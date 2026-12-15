using NesRecompiler.Discovery;
using Recompiler.Core;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteActionRoster(Dictionary<string, string> files, string name, EntryStorage storage, ActionRuleSource rule)
    {
        if (new ActionScheduleRecovery().Find(map, storage) is not { } schedule ||
            Operations.ContainsKey(schedule.Compare.Code) || Operations.ContainsKey(schedule.Keep.Code))
        {
            return;
        }
        var keep = schedule.Keep.Code;
        var compare = schedule.Compare.Code;
        var member = $"Order_{name}";
        files[$"Rules/{name}/ActionOrder.cs"] = rule.Order();
        Operations.Add(compare, $"machine.CompareXForBranch({Read(compare)});");
        Operations.Add(keep, $"machine.BranchOnComparison(0x{keep.Opcode:X2}, 0x{keep.Operand:X2}, {member}.InRange);");
        bindings.Add((name, "ActionOrder.InRange", keep));
        Record(name, "SlotCount", schedule.Count);
        Record(name, "KeepSlot", schedule.Keep);
        Record(name, "Selected", schedule.Restore);

        files[$"Recompiled/{name}/ActionRoster.cs"] = $$"""
            using System;
            using NesRecompiler.Runtime;

            public sealed partial class RecompiledProgram
            {
                private readonly Recovered.{{name}}.ActionOrder {{member}} = new();
            }

            namespace Recovered.{{name}}
            {
                public sealed class ActionRoster
                {
                    private readonly DendyConsole console;
                    public event Action<Entry>? Selected;

                    public ActionRoster(DendyConsole console)
                    {
                        this.console = console;
                        console.BeforeInstruction(0x{{schedule.Restore.Code.ProgramOffset:X5}}, Select);
                    }

                    public int Count => console.Peek(0x{{schedule.Count.Code.Operand:X2}});

                    public Entry Read(int slot)
                    {
                        if (slot < 1 || slot > Count)
                        {
                            throw new ArgumentOutOfRangeException(nameof(slot));
                        }
                        return new Entry(slot, new Position(
                            console.Peek((ushort)(0x{{storage.RestoreX.Code.Operand:X4}} + slot)),
                            console.Peek((ushort)(0x{{storage.RestoreY.Code.Operand:X4}} + slot))));
                    }

                    private void Select(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
                    {
                        var slot = ram[0x{{storage.Index.Code.Operand:X2}}];
                        if (pc == 0x{{schedule.Restore.Pc:X4}} && slot >= 1 && slot <= Count)
                        {
                            Selected?.Invoke(Read(slot));
                        }
                    }
                }
            }
            """;
    }
}
