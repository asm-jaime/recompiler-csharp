using NesRecompiler.Discovery;
using Recompiler.Core;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteActionMotion(Dictionary<string, string> files, string name, EntryStorage storage,
        ReturnedDecision decision, ActionRuleSource rule)
    {
        if (new ActionMotionRecovery().Find(decision, storage) is not { } motion)
        {
            return;
        }
        WriteActionSteps(files, name, motion.Steps, new ActionAlignmentRecovery(map).Find(motion, decision));
        var checks = WriteActionChecks(files, name, motion, storage, decision);
        string Scratch(MotionField? field) => field switch
        {
            null => "null",
            _ => $"ram[0x{field.Scratch.Code.Operand:X2}]"
        };
        string Saved(MotionField? field) => field switch
        {
            null => "null",
            _ => $"ram[0x{field.Save.Code.Operand:X4} + slot]"
        };
        var hooks = motion.Saves.Select((site, index) =>
            $"        console.AfterInstruction(0x{site.Code.ProgramOffset:X5}, (frame, pc, offset, ram, state) => SaveField({index}, pc == 0x{site.Pc:X4}, ram, state.X));");
        Record(name, "FacingDecreaseX", motion.Left);
        Record(name, "FacingIncreaseX", motion.Right);
        Record(name, "SavedFacing", motion.Facing.Save);
        Record(name, "SavedOffsetX", motion.Horizontal.Save);
        if (motion.Vertical is { } vertical)
        {
            Record(name, "SavedOffsetY", vertical.Save);
        }
        files[$"Rules/{name}/ActionMotion.cs"] = rule.Motion();
        files[$"Recompiled/{name}/LiveMotion.cs"] = $$"""
            using System;
            using NesRecompiler.Runtime;

            namespace Recovered.{{name}};

            public sealed partial class LiveActions
            {
                public event Action<ActionMotion>? Moved;
                private Decision? moving;
                private ActionPosition before;
                private int savedFields;
                private ActionVeto veto;
                private byte? firstCheck;
                private byte? secondCheck;

                partial void WatchMotion(DendyConsole console)
                {
            {{string.Join("\n", hooks.Concat(checks))}}
                }

                partial void ResetMotion() => moving = null;

                partial void BeginMotion(Decision choice, ReadOnlySpan<byte> ram)
                {
                    moving = choice;
                    savedFields = 0;
                    veto = ActionVeto.Unknown;
                    firstCheck = null;
                    secondCheck = null;
                    before = new ActionPosition(choice.Entry, {{Scratch(motion.Horizontal)}}, {{Scratch(motion.Vertical)}},
                        Facing({{Scratch(motion.Facing)}}));
                }

                private void SaveField(int index, bool atSite, ReadOnlySpan<byte> ram, int slot)
                {
                    if (moving is not { } choice || !atSite || choice.Slot != slot ||
                        ram[0x{{storage.Index.Code.Operand:X2}}] != slot || savedFields != index)
                    {
                        ResetMotion();
                        return;
                    }
                    savedFields++;
                    if (savedFields == {{motion.Saves.Length}})
                    {
                        ResetMotion();
                        var cell = new Position(ram[0x{{storage.SaveX.Code.Operand:X4}} + slot], ram[0x{{storage.SaveY.Code.Operand:X4}} + slot]);
                        var after = new ActionPosition(cell, {{Saved(motion.Horizontal)}}, {{Saved(motion.Vertical)}},
                            Facing({{Saved(motion.Facing)}}));
                        Moved?.Invoke(new ActionMotion(choice, before, after, veto, firstCheck, secondCheck));
                    }
                }

                private HorizontalFacing Facing(byte value) => value switch
                {
                    {{motion.Left.Code.Operand}} => HorizontalFacing.DecreaseX,
                    {{motion.Right.Code.Operand}} => HorizontalFacing.IncreaseX,
                    _ => HorizontalFacing.Unknown
                };
            }
            """;
    }
}
