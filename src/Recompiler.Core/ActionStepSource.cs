namespace Recompiler.Core;

public sealed record AxisStep(string Name, bool Increasing, int Limit, int Reset);

public sealed class ActionStepSource(string name)
{
    public string Write(IEnumerable<AxisStep> steps) => $$"""
        namespace Recovered.{{name}};

        public readonly record struct AxisPosition(byte Cell, byte Offset);

        public sealed class ActionStep
        {
        {{string.Join("\n\n", steps.Select(Method))}}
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
