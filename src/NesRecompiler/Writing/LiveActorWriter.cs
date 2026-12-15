using NesRecompiler.Decoding;
using NesRecompiler.Discovery;
using Recompiler.Core;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteLiveActors(Dictionary<string, string> files, ActorStorage storage, string actor)
    {
        if (new ActorLoopRecovery(map).Find(storage, actor) is not { } loop ||
            Operations.ContainsKey(storage.X.Load.Code) || Operations.ContainsKey(storage.Y.Load.Code))
        {
            return;
        }
        var source = new MovementSource(loop.Model);
        files[$"Rules/{actor}/Values.cs"] = source.Values();
        files[$"Rules/{actor}/Movement.cs"] = source.Movement();
        var branch = loop.Gate.Next!;
        bindings.Add((actor, "Movement.CanMove", branch.Code));
        var member = $"Movement_{actor}";
        files[$"Recompiled/{actor}/MovementAdapter.cs"] = $$"""
            public sealed partial class RecompiledProgram
            {
                private readonly Recovered.{{actor}}.Movement {{member}} = new();
            }
            """;
        Operations.Add(branch.Code, $"machine.BranchIfNotEqual(0x{branch.Code.Operand:X2}, !{member}.CanMove(blocked: !machine.Zero));");
        BindProposals(storage, actor, member);
        BindAlignment(loop.Align, loop.Model.Alignment.Axis, actor, member);
        Record(actor, "CanMove", branch);
        summary.Add($"Rules/{actor}/Movement.cs runs independently. The timed game shares alignment and proposals and calls CanMove at the veto branch.");
        files[$"Recompiled/{actor}/LiveActors.cs"] = Observer(storage, loop, source);
        summary.Add($"See Recompiled/{actor}/LiveActors.cs for live selection, proposals, results and drawing copies.");
        summary.Add($"Rules/{actor}/Values.cs defines immutable snapshots. A slot may have another occupant next frame.");
        Record(actor, "Active", loop.Active);
        Record(actor, "Request", loop.Request);
        Record(actor, "Align", loop.Align);
        Record(actor, "Gate", loop.Gate);
        Record(actor, "Finish", loop.Finish);
        Record(actor, "DrawingIndex", loop.Draw);
        Record(actor, "DrawingStoreY", loop.StoreY);
    }

    private string ReadIndexed(TraceSite field)
    {
        var address = $"0x{field.Code.Operand:X4} + slot";
        if (field.Code.Mode == AddressMode.ZeroPageX)
        {
            address = $"unchecked((byte)({address}))";
        }
        return $"ram[{address}]";
    }

    private string Observer(ActorStorage storage, ActorLoop loop, MovementSource source)
    {
        var hooks = new[]
        {
            (loop.Request, "Select"), (loop.Gate, "Propose"), (storage.Selector, "Commit"),
            (loop.Finish, "Finish")
        };
        var subscriptions = hooks.Select(pair =>
            $"        console.BeforeInstruction(0x{pair.Item1.Code.ProgramOffset:X5}, {pair.Item2});");
        var buffer = loop.Buffer;
        return $$"""
            using System;
            using NesRecompiler.Runtime;

            namespace Recovered.{{loop.Model.Name}};

            public sealed class LiveActors
            {
                public event Action<Actor>? Selected;
                public event Action<Proposal>? Proposed;
                public event Action<Result>? Finished;
                public event Action<Drawing>? Drawn;
                private int selected = -1;
                private int drawing = -1;
                private Outcome outcome;

                public LiveActors(DendyConsole console)
                {
            {{string.Join("\n", subscriptions)}}
                    console.AfterInstruction(0x{{loop.StoreY.Code.ProgramOffset:X5}}, Draw);
                }

            {{source.Decode()}}

                private Actor Read(ReadOnlySpan<byte> ram, int slot)
                {
                    var request = {{ReadIndexed(loop.Request)}};
                    var direction = request switch
                    {
                        0 => Direction.None,
                        _ => Decode(request & {{loop.Heading.Mask}})
                    };
                    var facing = Decode({{ReadIndexed(loop.Heading.Field)}} & {{loop.Heading.Mask}});
                    return new Actor(slot, direction, facing,
                        new Position({{ReadIndexed(storage.X.Load)}}, {{ReadIndexed(storage.Y.Load)}}));
                }

                private void Select(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
                {
                    int slot = registers[1];
                    if (pc != 0x{{loop.Request.Pc:X4}} || slot != ram[0x{{storage.Selector.Code.Operand:X2}}] ||
                        {{ReadIndexed(loop.Active)}} == 0)
                    {
                        return;
                    }
                    selected = slot;
                    outcome = Outcome.Idle;
                    Selected?.Invoke(Read(ram, slot));
                }

                private void Propose(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
                {
                    if (pc != 0x{{loop.Gate.Pc:X4}} || selected != registers[1])
                    {
                        return;
                    }
                    outcome = Outcome.Blocked;
                    var target = new Position(ram[0x{{storage.X.Scratch!.Code.Operand:X2}}], ram[0x{{storage.Y.Scratch!.Code.Operand:X2}}]);
                    Proposed?.Invoke(new Proposal(Read(ram, selected), target));
                }

                private void Commit(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
                {
                    if (pc == 0x{{storage.Selector.Pc:X4}} && selected == ram[0x{{storage.Selector.Code.Operand:X2}}])
                    {
                        outcome = Outcome.Committed;
                    }
                }

                private void Finish(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
                {
                    if (pc != 0x{{loop.Finish.Pc:X4}} || selected != registers[1])
                    {
                        return;
                    }
                    Finished?.Invoke(new Result(Read(ram, selected), outcome));
                    drawing = selected;
                    selected = -1;
                }

                private void Draw(int frame, int pc, int offset, ReadOnlySpan<byte> ram, CpuState state)
                {
                    if (pc != 0x{{loop.StoreY.Pc:X4}} || drawing != state.X)
                    {
                        return;
                    }
                    int index = state.Y;
                    if (index % 4 == 0)
                    {
                        var screen = new Position(ram[0x{{buffer + 3:X4}} + index], ram[0x{{buffer:X4}} + index]);
                        Drawn?.Invoke(new Drawing(drawing, index / 4, screen));
                    }
                    drawing = -1;
                }
            }
            """;
    }
}
