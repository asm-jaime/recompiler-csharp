namespace Recompiler.Core;

public sealed record FrameRange(int First, int Last);

public sealed class PoseSource(string name)
{
    public string Write(FrameRange horizontal, FrameRange up, FrameRange down) => $$"""
        namespace Recovered.{{name}};

        public readonly record struct Pose(byte Frame, Direction Horizontal)
        {
            public Direction Facing => Frame switch
            {
                >= {{horizontal.First}} and <= {{horizontal.Last}} => Horizontal,
                >= {{up.First}} and <= {{up.Last}} => Direction.Up,
                >= {{down.First}} and <= {{down.Last}} => Direction.Down,
                _ => Direction.Unknown
            };
        }
        """;
}
