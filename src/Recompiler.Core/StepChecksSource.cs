namespace Recompiler.Core;

public sealed class StepChecksSource(string actor, int firstMinimum, int secondMinimum)
{
    public string Write() => $$"""
        namespace Recovered.{{actor}};

        public enum Veto { None, First, Second }

        public sealed class StepChecks
        {
            public Veto Check(byte first, System.Func<byte> readSecond)
            {
                if (first >= 128 || first != 0 && BelowFirstMinimum(first))
                {
                    return Veto.First;
                }

                var second = readSecond();
                if (second >= 128 || second != 0 && BelowSecondMinimum(second))
                {
                    return Veto.Second;
                }
                return Veto.None;
            }

            public bool BelowFirstMinimum(byte value) => value < {{firstMinimum}};
            public bool BelowSecondMinimum(byte value) => value < {{secondMinimum}};
        }
        """;
}
