namespace Recompiler.Core;

public sealed partial class MovementSource
{
    public string Attempt()
    {
        var signed = model.CoordinateBits switch
        {
            8 => "sbyte",
            16 => "short",
            32 => "int",
            _ => throw new NotSupportedException()
        };
        return $$"""
            namespace Recovered.{{model.Name}};

            public readonly record struct Attempt(Actor? BeforeTurn, bool? Aligned, Proposal Proposal,
                byte? FirstCheck, byte? SecondCheck, Veto Veto, Result Result)
            {
                public bool? Turned
                {
                    get
                    {
                        if (BeforeTurn is not { } before || before.Facing == Direction.Unknown ||
                            Proposal.Actor.Facing == Direction.Unknown)
                        {
                            return null;
                        }
                        return before.Facing != Proposal.Actor.Facing;
                    }
                }

                public int DeltaX => unchecked(({{signed}})(Result.Actor.Position.X - Proposal.Actor.Position.X));
                public int DeltaY => unchecked(({{signed}})(Result.Actor.Position.Y - Proposal.Actor.Position.Y));
            }
            """;
    }

    public string Movement()
    {
        var alignment = model.Alignment;
        var type = model.CoordinateType;
        return $$"""
            namespace Recovered.{{model.Name}};

            public sealed class World
            {
                public int[] BlockedSlots { get; init; } = [];

                public bool Blocks(int slot) => System.Array.IndexOf(BlockedSlots, slot) >= 0;
            }

            public sealed class Movement
            {
                public Result Update(Actor actor, World world)
                {
                    if (actor.Request == Direction.None)
                    {
                        return new Result(actor, Outcome.Idle);
                    }

                    if (actor.Facing != actor.Request)
                    {
                        actor = actor with { Facing = actor.Request, Position = Align(actor.Position) };
                    }
                    var target = Propose(actor.Position, actor.Facing);
                    if (!CanMove(world.Blocks(actor.Slot)))
                    {
                        return new Result(actor, Outcome.Blocked);
                    }
                    return new Result(actor with { Position = target }, Outcome.Committed);
                }

            {{AlignmentProperties(alignment)}}

                public Position Align(Position position)
                {
                    var aligned = unchecked(({{type}})((position.{{alignment.Axis}} + Bias{{alignment.Axis}}) & Mask{{alignment.Axis}}));
                    return position with { {{alignment.Axis}} = aligned };
                }

            {{ProposalMethod()}}

                public bool CanMove(bool blocked) => !blocked;

                public Drawing Draw(Actor actor, int sprite) => new(actor.Slot, sprite, actor.Position);
            }
            """;
    }

    private string AlignmentProperties(TurnAlignment alignment) => $$"""
            public {{model.CoordinateType}} Bias{{alignment.Axis}} => {{CoordinateLiteral(alignment.Bias)}};
            public {{model.CoordinateType}} Mask{{alignment.Axis}} => {{CoordinateLiteral(alignment.Mask)}};
        """;

    private string CoordinateLiteral(int value) => model.CoordinateBits switch
    {
        8 => unchecked((byte)value).ToString(),
        16 => unchecked((ushort)value).ToString(),
        32 => unchecked((uint)value).ToString(),
        _ => throw new NotSupportedException()
    };

    private string ProposalMethod()
    {
        var cases = model.UniqueSteps
            .Select(delta => $"        Direction.{delta.Direction} => new(ProposeX(position.X, {delta.X}), ProposeY(position.Y, {delta.Y})),");
        return $$"""
                public Position Propose(Position position, Direction facing) => facing switch
                {
            {{string.Join("\n", cases)}}
                    _ => throw new System.ArgumentOutOfRangeException(nameof(facing))
                };

                public {{model.CoordinateType}} ProposeX({{model.CoordinateType}} x, int delta) => unchecked(({{model.CoordinateType}})(x + delta));

                public {{model.CoordinateType}} ProposeY({{model.CoordinateType}} y, int delta) => unchecked(({{model.CoordinateType}})(y + delta));
            """;
    }

    public string TurningMovement(TurnAlignment vertical)
    {
        var horizontal = model.Alignment;
        return $$"""
            namespace Recovered.{{model.Name}};

            public sealed class Movement
            {
                private readonly StepChecks checks = new();
                public System.Func<Actor, Position, bool> CanCommitHorizontal { get; set; } = (actor, target) => true;

                public Result Update(Actor actor, byte first, System.Func<byte> readSecond)
                {
                    if (actor.Request == Direction.None)
                    {
                        return new Result(actor, Outcome.Idle);
                    }

                    actor = Turn(actor);
                    var target = Propose(actor.Position, actor.Facing);
                    if (checks.Check(first, readSecond) != Veto.None)
                    {
                        return new Result(actor, Outcome.Blocked);
                    }
                    var allowed = CanCommitHorizontal(actor, target);
                    var column = CommitHorizontal(actor.Position.X, target.X, allowed);
                    var stored = target with { X = column };
                    return new Result(actor with { Position = stored }, Outcome.Committed);
                }

                public {{model.CoordinateType}} CommitHorizontal({{model.CoordinateType}} currentX, {{model.CoordinateType}} proposedX, bool allowed)
                {
                    if (!allowed)
                    {
                        return currentX;
                    }
                    return proposedX;
                }

            {{AlignmentProperties(horizontal)}}
            {{AlignmentProperties(vertical)}}

                public Actor Turn(Actor actor)
                {
                    var position = actor.Position;
                    if (NeedsAlignment(actor.Facing, actor.Request))
                    {
                        position = new Position(
                            unchecked(({{model.CoordinateType}})((position.X + BiasX) & MaskX)),
                            unchecked(({{model.CoordinateType}})((position.Y + BiasY) & MaskY)));
                    }
                    return actor with { Position = position, Facing = actor.Request };
                }

                public bool NeedsAlignment(Direction facing, Direction request) => (facing, request) switch
                {
                    (Direction.Left or Direction.Right, Direction.Up or Direction.Down) => true,
                    (Direction.Up or Direction.Down, Direction.Left or Direction.Right) => true,
                    _ => false
                };

            {{ProposalMethod()}}
            }
            """;
    }
}
