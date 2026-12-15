namespace Recompiler.Core;

public enum Direction { Unknown, None, Up, Down, Left, Right }

public readonly record struct Displacement(int X, int Y)
{
    public Direction Direction => (X, Y) switch
    {
        (> 0, 0) => Direction.Right,
        (< 0, 0) => Direction.Left,
        (0, > 0) => Direction.Down,
        (0, < 0) => Direction.Up,
        _ => Direction.Unknown
    };
}

public enum Axis { X, Y }

public sealed record TurnAlignment(Axis Axis, int Bias, int Mask);

public sealed record MovementModel(string Name, int CoordinateBits, IReadOnlyDictionary<int, Displacement> Steps,
    TurnAlignment Alignment)
{
    public IEnumerable<Displacement> UniqueSteps => Steps.Values.Distinct()
        .Where(step => step.Direction != Direction.Unknown)
        .GroupBy(step => step.Direction).Where(group => group.Count() == 1)
        .Select(group => group.Single()).OrderBy(step => step.Direction);

    public string CoordinateType => CoordinateBits switch
    {
        8 => "byte",
        16 => "ushort",
        32 => "uint",
        _ => throw new NotSupportedException($"Unsupported coordinate width {CoordinateBits}.")
    };
}

public sealed partial class MovementSource(MovementModel model)
{
    public string Values() =>
        new ActorSource(model.Name, model.CoordinateType).Values();

    public string Decode() => new ActorSource(model.Name, model.CoordinateType)
        .Decode(model.Steps.Where(pair => model.UniqueSteps.Contains(pair.Value)));
}

public sealed class ActorSource(string name, string coordinateType)
{

    public string Values() => $$"""
        namespace Recovered.{{name}};

        public enum Direction { {{string.Join(", ", Enum.GetNames<Direction>())}} }
        public enum Outcome { Idle, Blocked, Committed }

        public readonly record struct Position({{coordinateType}} X, {{coordinateType}} Y);
        public readonly record struct Actor(int Slot, Direction Request, Direction Facing, Position Position);
        public readonly record struct Proposal(Actor Actor, Position Target);
        public readonly record struct Result(Actor Actor, Outcome Outcome);
        public readonly record struct Drawing(int Slot, int Sprite, Position Screen);
        """;

    public string Decode(IEnumerable<KeyValuePair<int, Displacement>> steps)
    {
        var cases = steps
            .OrderBy(pair => pair.Key).Select(pair => $"        {pair.Key} => Direction.{pair.Value.Direction},");
        return $$"""
                private Direction Decode(int code) => code switch
                {
            {{string.Join("\n", cases)}}
                    _ => Direction.Unknown
                };
            """;
    }
}
