namespace Recompiler.Core;

public sealed class ActionRuleSource(string name, UnsignedRelation x, UnsignedRelation y)
{
    public string Motion() => $$"""
        namespace Recovered.{{name}};

        public enum ActionVeto { Unknown, None, Boundary, First, Second }
        public enum HorizontalFacing { Unknown, DecreaseX, IncreaseX }

        public readonly record struct ActionPosition(Position Cell, byte OffsetX, byte? OffsetY, HorizontalFacing Facing);

        public readonly record struct ActionMotion(Decision Decision, ActionPosition Before, ActionPosition After,
            ActionVeto Veto, byte? FirstCheck, byte? SecondCheck)
        {
            public bool CrossedCell => Before.Cell != After.Cell;
        }
        """;

    public string Order() => $$"""
        namespace Recovered.{{name}};

        public readonly record struct Entry(int Slot, Position Position);

        public sealed class ActionOrder
        {
            public byte Next(byte previous, byte count)
            {
                var slot = unchecked((byte)(previous + 1));
                if (InRange(count, slot))
                {
                    return slot;
                }
                return 1;
            }

            public bool InRange(byte count, byte slot) => slot <= count;
        }
        """;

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
