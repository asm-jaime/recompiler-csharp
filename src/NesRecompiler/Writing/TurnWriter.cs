using NesRecompiler.Discovery;
using Recompiler.Core;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteTurn(Dictionary<string, string> files, ActorStorage storage, string actor, RangeCheck first, RangeCheck second)
    {
        if (new TurnRecovery(map).Find(storage, actor) is not { } turn ||
            Operations.ContainsKey(storage.X.Load.Code) || Operations.ContainsKey(storage.Y.Load.Code) ||
            Operations.ContainsKey(turn.Compare.Code) || Operations.ContainsKey(turn.Skip.Code))
        {
            return;
        }
        var source = new MovementSource(turn.Model);
        files[$"Rules/{actor}/Values.cs"] = source.Values();
        files[$"Rules/{actor}/Attempt.cs"] = source.Attempt();
        files[$"Rules/{actor}/Movement.cs"] = source.TurningMovement(turn.Vertical);
        files[$"Recompiled/{actor}/LiveActors.cs"] = TurnObserver(storage, turn, first, second, source);
        var member = $"Turn_{actor}";
        files[$"Recompiled/{actor}/TurnAdapter.cs"] = $$"""
            public sealed partial class RecompiledProgram
            {
                private readonly Recovered.{{actor}}.TurnAdapter {{member}} = new();
            }

            namespace Recovered.{{actor}}
            {
                internal sealed class TurnAdapter
                {
                    internal Movement Movement { get; } = new();

                    public bool SkipAlignment(NesRecompiler.Runtime.RecompiledMachine machine, byte reversed, byte request)
                    {
                        var facing = Decode(reversed ^ {{turn.Reverse.Code.Operand}});
                        var requested = Decode(request);
                        if (facing == Direction.Unknown || requested == Direction.Unknown || facing == requested)
                        {
                            machine.UseFallback("Raw direction comparison");
                            return reversed == request;
                        }
                        return !Movement.NeedsAlignment(facing, requested);
                    }

            {{source.Decode().Replace("\n", "\n    ").Insert(0, "    ")}}
                }
            }
            """;
        var branch = turn.Skip.Code;
        bindings.Add((actor, "Movement.NeedsAlignment", branch));
        Operations.Add(turn.Compare.Code, $"machine.CompareForBranch({Read(turn.Compare.Code)});");
        Operations.Add(branch, $"machine.BranchOnComparison(0x{branch.Opcode:X2}, 0x{branch.Operand:X2}, (value, request) => {member}.SkipAlignment(machine, value, request));");
        BindProposals(storage, actor, $"{member}.Movement");
        BindAlignment(turn.AlignX, Axis.X, actor, $"{member}.Movement");
        BindAlignment(turn.AlignY, Axis.Y, actor, $"{member}.Movement");
        Record(actor, "BeforeTurn", turn.Facing);
        Record(actor, "Request", turn.Request);
        Record(actor, "Reverse", turn.Reverse);
        Record(actor, "SkipAlignment", turn.Skip);
        Record(actor, "AlignX", turn.AlignX);
        Record(actor, "AlignY", turn.AlignY);
        Record(actor, "SetFacing", turn.SetFacing);
        Record(actor, "Staged", turn.Proposal);
        summary.Add($"Rules/{actor}/Movement.cs combines a turn with one attempted step given the two check values.");
        summary.Add("The game calls NeedsAlignment on turns and ProposeX and ProposeY with signed steps. Timing and eligibility for a step remain in Recompiled/.");
        summary.Add($"Recompiled/{actor}/LiveActors.cs exposes selection at the turn, proposals and paired store results.");
        summary.Add("A missing turn this frame leaves Request unknown. A turn alone does not imply a proposal.");
    }

    private void BindProposals(ActorStorage storage, string actor, string movement)
    {
        foreach (var (axis, addition) in new[] { ("X", storage.X.Load.Code), ("Y", storage.Y.Load.Code) })
        {
            Operations.Add(addition, $"machine.AddDisplacement({Read(addition)}, {movement}.Propose{axis});");
            bindings.Add((actor, $"Movement.Propose{axis}", addition));
        }
    }

    private void BindAlignment(TraceSite load, Axis axis, string actor, string movement)
    {
        var bias = load.Next!.Next!;
        var mask = bias.Next!;
        foreach (var (property, site) in new[] { ($"Bias{axis}", bias), ($"Mask{axis}", mask) })
        {
            var code = site.Code;
            var operand = $"machine.Immediate(0x{code.Opcode:X2}, 0x{code.Operand:X2}, {movement}.{property})";
            Operations.Add(code, $"machine.{code.Operation}({operand});");
            bindings.Add((actor, $"Movement.{property}", code));
            Record(actor, property, site);
        }
    }

    private string TurnObserver(ActorStorage storage, Turn turn, RangeCheck first, RangeCheck second, MovementSource source)
    {
        var selector = storage.Selector.Code.Operand;
        var reject = first.High.TakenPc;
        var complete = storage.SaveY.Next!;
        var hooks = new[] { turn.Facing, turn.AlignX, turn.Proposal, first.High, second.High, storage.SaveY, complete }
            .Select(site => site.Pc).Append(reject).Distinct().Select(pc =>
                $"        console.BeforeInstruction(0x{map.Cartridge.ProgramOffset(pc):X5}, Observe);");
        return $$"""
            using System;
            using NesRecompiler.Runtime;

            namespace Recovered.{{turn.Model.Name}};

            public sealed class LiveActors
            {
                public event Action<Actor>? Selected;
                public event Action<Proposal>? Proposed;
                public event Action<Result, Veto>? Finished;
                public event Action<Attempt>? Attempted;
                private readonly (int Frame, Actor? Before, bool Aligned)[] turns = new (int, Actor?, bool)[256];
                private Actor? beforeTurn;
                private bool? aligned;
                private Proposal proposal;
                private byte? firstCheck;
                private byte? secondCheck;
                private int pending = -1;
                private Veto check;

                public LiveActors(DendyConsole console)
                {
            {{string.Join("\n", hooks)}}
                }

            {{source.Decode()}}

                private Actor Read(int frame, ReadOnlySpan<byte> ram, int slot)
                {
                    var request = Direction.Unknown;
                    if (turns[slot].Frame == frame && turns[slot].Before is { } before)
                    {
                        request = before.Request;
                    }
                    var facing = Decode({{ReadIndexed(turn.Facing)}} & {{turn.Heading.Mask}});
                    return new Actor(slot, request, facing,
                        new Position({{ReadIndexed(storage.X.Load)}}, {{ReadIndexed(storage.Y.Load)}}));
                }

                private void Observe(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
                {
                    var slot = registers[1];
                    if (pc == 0x{{turn.Facing.Pc:X4}})
                    {
                        var request = Decode(ram[0x{{turn.Request.Code.Operand:X2}}]);
                        var actor = Read(frame, ram, slot) with { Request = request };
                        turns[slot] = (frame, actor, false);
                        Selected?.Invoke(actor);
                    }
                    if (pc == 0x{{turn.AlignX.Pc:X4}} && turns[slot].Frame == frame)
                    {
                        turns[slot].Aligned = true;
                    }
                    if (pc == 0x{{turn.Proposal.Pc:X4}} && ram[0x{{selector:X2}}] == slot)
                    {
                        pending = slot;
                        check = Veto.None;
                        firstCheck = null;
                        secondCheck = null;
                        beforeTurn = null;
                        aligned = null;
                        if (turns[slot].Frame == frame && turns[slot].Before is { } before)
                        {
                            beforeTurn = before;
                            aligned = turns[slot].Aligned;
                        }
                        var target = new Position(ram[0x{{storage.X.Scratch!.Code.Operand:X2}}], ram[0x{{storage.Y.Scratch!.Code.Operand:X2}}]);
                        proposal = new Proposal(Read(frame, ram, slot), target);
                        Proposed?.Invoke(proposal);
                    }
                    if (pending < 0 || pending != ram[0x{{selector:X2}}])
                    {
                        return;
                    }
                    if (pc == 0x{{first.High.Pc:X4}})
                    {
                        firstCheck = registers[0];
                        check = Veto.First;
                    }
                    if (pc == 0x{{second.High.Pc:X4}})
                    {
                        secondCheck = registers[0];
                        check = Veto.Second;
                    }
                    if (pc == 0x{{storage.SaveY.Pc:X4}} && slot == pending)
                    {
                        check = Veto.None;
                    }
                    if (pc == 0x{{reject:X4}} || pc == 0x{{complete.Pc:X4}})
                    {
                        var outcome = check switch { Veto.None => Outcome.Committed, _ => Outcome.Blocked };
                        var result = new Result(Read(frame, ram, pending), outcome);
                        Finished?.Invoke(result, check);
                        Attempted?.Invoke(new Attempt(beforeTurn, aligned, proposal, firstCheck, secondCheck, check, result));
                        turns[pending] = default;
                        pending = -1;
                    }
                }
            }
            """;
    }
}
