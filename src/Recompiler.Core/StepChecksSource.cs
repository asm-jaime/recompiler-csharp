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
                if (RejectHigh(first) || !SkipMinimum(first) && BelowFirstMinimum(first))
                {
                    return Veto.First;
                }

                var second = readSecond();
                if (RejectHigh(second) || !SkipMinimum(second) && BelowSecondMinimum(second))
                {
                    return Veto.Second;
                }
                return Veto.None;
            }

            public bool RejectHigh(byte value) => value >= 128;
            public bool SkipMinimum(byte value) => value == 0;
            public bool BelowFirstMinimum(byte value) => value < {{firstMinimum}};
            public bool BelowSecondMinimum(byte value) => value < {{secondMinimum}};
        }
        """;
}
