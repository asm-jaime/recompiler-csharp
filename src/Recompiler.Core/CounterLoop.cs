namespace Recompiler.Core;

public sealed record CounterLoop(InstructionEffect Change, InstructionEffect Branch);

public sealed class CounterRecovery : IAnalysisPass<EffectGraph, CounterLoop>
{
    public IEnumerable<CounterLoop> Discover(EffectGraph graph)
    {
        foreach (var change in graph.Sites)
        {
            if (change is { Kind: EffectKind.ChangeRegister, Register: not null, RegisterBits: 8 or 16,
                    Delta: 1 or -1, ReadsFlags: ConditionFlag.None } &&
                change.WritesFlags.HasFlag(ConditionFlag.Zero) &&
                graph.At(change.Next) is { Kind: EffectKind.BranchIfNotZero } branch &&
                branch.Target == change.Address)
            {
                yield return new CounterLoop(change, branch);
            }
        }
    }
}

public sealed class CounterSource(CounterLoop loop)
{
    public string Write(string name)
    {
        var type = loop.Change.RegisterBits switch
        {
            8 => "byte",
            16 => "ushort",
            _ => throw new NotSupportedException()
        };
        var operation = loop.Change.Delta switch { 1 => "+", _ => "-" };
        return $$"""
            namespace Recovered
            {
                public sealed class {{name}}
                {
                    public {{type}} Update({{type}} value) => unchecked(({{type}})(value {{operation}} 1));
                    public bool Repeat(bool reachedZero) => !reachedZero;

                    public uint Iterations({{type}} value)
                    {
                        uint count = 0;
                        do
                        {
                            value = Update(value);
                            count++;
                        }
                        while (Repeat(value == 0));
                        return count;
                    }
                }
            }
            """;
    }
}
