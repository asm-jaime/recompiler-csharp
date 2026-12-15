namespace Recompiler.Core;

public enum UnsignedRelation { Below, AtLeast, Equal, Different }

public sealed class UnsignedComparison
{
    public string Operator(UnsignedRelation relation) => relation switch
    {
        UnsignedRelation.Below => "<",
        UnsignedRelation.AtLeast => ">=",
        UnsignedRelation.Equal => "==",
        UnsignedRelation.Different => "!=",
        _ => throw new ArgumentOutOfRangeException()
    };
}

public sealed record IndexedStep(string Name, int Last, UnsignedRelation Condition, byte WhenTrue, byte WhenFalse);

public sealed class IndexedStepSource(IndexedStep step)
{
    public string Write()
    {
        var comparison = new UnsignedComparison().Operator(step.Condition);
        return $$"""
            namespace Recovered.{{step.Name}};

            public readonly record struct Update(byte Step, byte Value, int CopyIndex);

            public sealed class IndexedStep
            {
                public byte WhenTrue => 0x{{step.WhenTrue:X2}};
                public byte WhenFalse => 0x{{step.WhenFalse:X2}};

                public bool Choose(byte value, byte target) => value {{comparison}} target;

                public byte Advance(byte value, byte step) => unchecked((byte)(value + step));

                public Update[] Run(byte[] values, byte target)
                {
                    var updates = new Update[{{step.Last + 1}}];
                    for (var index = {{step.Last}}; index >= 0; index--)
                    {
                        var value = values[index];
                        var step = WhenFalse;
                        if (Choose(value, target))
                        {
                            step = WhenTrue;
                        }
                        values[index] = Advance(value, step);
                        updates[index] = new Update(step, values[index], index * 4);
                    }
                    return updates;
                }
            }
            """;
    }
}
