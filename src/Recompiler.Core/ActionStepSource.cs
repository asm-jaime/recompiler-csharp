namespace Recompiler.Core;

public sealed record AxisStep(string Name, bool Increasing, int Limit, int Reset);

public sealed class ActionStepSource(string name)
{
    public string WriteAligned(IEnumerable<AxisStep> steps, int centerX, int centerY)
    {
        var methods = steps.ToArray();
        var update = $$"""
                public byte CenterX => {{centerX}};
                public byte CenterY => {{centerY}};

                public ActionPosition Update(ActionPosition position, ActionKind accepted)
                {
                    if (position.OffsetY is not { } offsetY)
                    {
                        throw new System.ArgumentException("Both offsets are required.", nameof(position));
                    }
                    var cell = position.Cell;
                    switch (accepted)
                    {
            {{string.Join("\n", methods.Select(Case))}}
                        default:
                            throw new System.ArgumentOutOfRangeException(nameof(accepted));
                    }
                }

                private byte Align(byte offset, byte center)
                {
                    if (offset < center)
                    {
                        return (byte)(offset + 1);
                    }
                    if (offset > center)
                    {
                        return (byte)(offset - 1);
                    }
                    return offset;
                }
            """;
        return Write([update, .. methods.Select(Method)]);
    }

    private string Case(AxisStep step)
    {
        if (step.Name.EndsWith('X'))
        {
            return $$"""
                            case ActionKind.{{step.Name}}:
                            {
                                var nextY = Align(offsetY, CenterY);
                                var nextX = {{step.Name}}(cell.X, position.OffsetX);
                                return new ActionPosition(new Position(nextX.Cell, cell.Y), nextX.Offset, nextY, HorizontalFacing.{{step.Name}});
                            }
                """;
        }
        return $$"""
                        case ActionKind.{{step.Name}}:
                        {
                            var nextX = Align(position.OffsetX, CenterX);
                            var nextY = {{step.Name}}(cell.Y, offsetY);
                            return new ActionPosition(new Position(cell.X, nextY.Cell), nextX, nextY.Offset, position.Facing);
                        }
            """;
    }

    public string Write(IEnumerable<AxisStep> steps) => Write(steps.Select(Method));

    private string Write(IEnumerable<string> methods) => $$"""
        namespace Recovered.{{name}};

        public readonly record struct AxisPosition(byte Cell, byte Offset);

        public sealed class ActionStep
        {
        {{string.Join("\n\n", methods)}}
        }
        """;

    private string Method(AxisStep step)
    {
        var sign = step.Increasing switch { true => "+", false => "-" };
        return $$"""
                public AxisPosition {{step.Name}}(byte cell, byte offset)
                {
                    var nextOffset = unchecked((byte)(offset {{sign}} 1));
                    if (StayOn{{step.Name}}(nextOffset))
                    {
                        return new AxisPosition(cell, nextOffset);
                    }
                    return new AxisPosition(unchecked((byte)(cell {{sign}} 1)), {{step.Reset}});
                }

                public bool StayOn{{step.Name}}(byte nextOffset) => nextOffset < {{step.Limit}};
            """;
    }
}
