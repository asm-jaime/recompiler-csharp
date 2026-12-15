using NesRecompiler.Discovery;
using Recompiler.Core;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteRoster(Dictionary<string, string> files, ActorStorage storage, string actor)
    {
        var directions = new DirectionRecovery();
        if (directions.Find(storage) is not { } heading ||
            new ActorDispatchRecovery(map).Find(storage, heading) is not { } dispatch ||
            directions.Deltas(map.Cartridge, heading) is not { } steps)
        {
            return;
        }
        var source = new ActorSource(actor, "byte");
        files.TryAdd($"Rules/{actor}/Values.cs", source.Values());
        var cases = dispatch.Actions.Select(pair => $"            {pair.Key} => SlotAction.{pair.Value},");
        files[$"Recompiled/{actor}/ActorRoster.cs"] = $$"""
            using System;
            using System.Collections.Generic;
            using NesRecompiler.Runtime;

            namespace Recovered.{{actor}};

            public enum SlotAction { Unknown, NoUpdate, Movement, Other }

            public readonly record struct SlotState(int Slot, SlotAction Action, Direction Facing, Position Position);

            public sealed class ActorRoster(DendyConsole console)
            {
                public int Count => {{dispatch.Count}};

                public SlotState Read(int slot)
                {
                    if (slot < 0 || slot >= Count)
                    {
                        throw new ArgumentOutOfRangeException(nameof(slot));
                    }
                    var state = console.Peek((ushort)(0x{{dispatch.Select.Code.Operand:X4}} + slot));
                    var action = ((state >> {{dispatch.Shift}}) & {{dispatch.Mask}}) switch
                    {
            {{string.Join("\n", cases)}}
                        _ => SlotAction.Unknown
                    };
                    var facing = Direction.Unknown;
                    if (action == SlotAction.Movement)
                    {
                        facing = Decode(state & {{heading.Mask}});
                    }
                    return new SlotState(slot, action, facing, new Position(
                        console.Peek((ushort)(0x{{storage.X.Base:X4}} + slot)),
                        console.Peek((ushort)(0x{{storage.Y.Base:X4}} + slot))));
                }

                public IEnumerable<SlotState> Updating()
                {
                    for (int slot = Count - 1; slot >= 0; slot--)
                    {
                        var state = Read(slot);
                        if (state.Action is SlotAction.Movement or SlotAction.Other)
                        {
                            yield return state;
                        }
                    }
                }

            {{source.Decode(steps)}}
            }
            """;
        Record(actor, "LastSlot", dispatch.Initial);
        Record(actor, "SlotState", dispatch.Select);
        Record(actor, "HandlerLow", dispatch.Low);
        Record(actor, "HandlerHigh", dispatch.High);
        Record(actor, "Dispatch", dispatch.Jump);
        summary.Add($"Recompiled/{actor}/ActorRoster.cs reads {dispatch.Count} current slots in loop order.");
        summary.Add("Updating lists handlers with observed work. A frame can skip the call. Movement means the handler can reach a proposal.");
        summary.Add("NoUpdate selects an immediate return. Other has no linked movement. Unknown means an unobserved handler.");
    }
}
