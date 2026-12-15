namespace Recompiler.Core;

public sealed partial class MovementSource
{
    public string Movement()
    {
        var alignment = model.Alignment;
        var type = model.CoordinateType;
        var cases = model.UniqueSteps
            .Select(delta => $"        Direction.{delta.Direction} => new({Offset("X", delta.X)}, {Offset("Y", delta.Y)}),");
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

                public Position Align(Position position)
                {
                    var aligned = unchecked(({{type}})((position.{{alignment.Axis}} + {{alignment.Bias}}) & {{alignment.Mask}}));
                    return position with { {{alignment.Axis}} = aligned };
                }

                public Position Propose(Position position, Direction facing) => facing switch
                {
            {{string.Join("\n", cases)}}
                    _ => throw new System.ArgumentOutOfRangeException(nameof(facing))
                };

                public bool CanMove(bool blocked) => !blocked;

                public Drawing Draw(Actor actor, int sprite) => new(actor.Slot, sprite, actor.Position);
            }
            """;
    }

    private string Offset(string axis, int delta) => delta switch
    {
        0 => $"position.{axis}",
        > 0 => $"unchecked(({model.CoordinateType})(position.{axis} + {delta}))",
        _ => $"unchecked(({model.CoordinateType})(position.{axis} - {-(long)delta}))"
    };
}
