namespace Recompiler.Core;

public sealed class ActionRuleSource(string name, UnsignedRelation x, UnsignedRelation y)
{
    public string Write(IEnumerable<string> actions)
    {
        var comparison = new UnsignedComparison();
        return $$"""
            namespace Recovered.{{name}};

            public enum ActionKind { Unknown, {{string.Join(", ", actions)}} }

            public readonly record struct Position(byte X, byte Y);
            public readonly record struct Decision(int Slot, Position Entry, Position Other, ActionKind Action);

            public sealed class ActionRule
            {
                public bool TestX(byte entry, byte other) => entry {{comparison.Operator(x)}} other;

                public bool TestY(byte entry, byte other) => entry {{comparison.Operator(y)}} other;
            }
            """;
    }
}
