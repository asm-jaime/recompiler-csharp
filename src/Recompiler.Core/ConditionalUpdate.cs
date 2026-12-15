namespace Recompiler.Core;

public sealed record ConditionalUpdate(InstructionEffect? Call, InstructionEffect Test,
    InstructionEffect Branch, InstructionEffect Change, InstructionEffect Exit);

public sealed class ConditionalUpdateRecovery : IAnalysisPass<EffectGraph, ConditionalUpdate>
{
    public IEnumerable<ConditionalUpdate> Discover(EffectGraph graph)
    {
        foreach (var start in graph.Sites)
        {
            InstructionEffect? call = null;
            var test = start;
            if (start is { Kind: EffectKind.Call, Target: { } target })
            {
                if (graph.At(target) is not { Kind: EffectKind.TestZero } helper ||
                    graph.At(helper.Next)?.Kind != EffectKind.Return)
                {
                    continue;
                }
                call = start;
                test = helper;
            }
            if (test is not { Kind: EffectKind.TestZero, Field: { } condition } ||
                graph.At(start.Next) is not { Kind: EffectKind.BranchIfZero or EffectKind.BranchIfNotZero } branch ||
                graph.At(branch.Next) is not { Kind: EffectKind.Add, Field: { } value } change ||
                graph.At(change.Next) is not { } exit || branch.Target != exit.Address ||
                condition.Index != value.Index || condition.IndexBits != value.IndexBits ||
                condition.BaseRegister != value.BaseRegister || condition.Bits != value.Bits || change.Delta == 0)
            {
                continue;
            }
            yield return new ConditionalUpdate(call, test, branch, change, exit);
        }
    }
}

public sealed class ConditionalUpdateSource(ConditionalUpdate update)
{
    public string Write(string name)
    {
        var type = update.Change.Field!.Bits switch
        {
            8 => "byte",
            16 => "ushort",
            32 => "uint",
            _ => throw new NotSupportedException()
        };
        var relation = update.Branch.Kind switch
        {
            EffectKind.BranchIfZero => "!=",
            EffectKind.BranchIfNotZero => "==",
            _ => throw new NotSupportedException()
        };
        var delta = update.Change.Delta;
        var change = delta switch
        {
            > 0 => "+",
            _ => "-"
        };
        var parameters = $"{type} value, {type} condition";
        var condition = "condition";
        if (update.Test.Field == update.Change.Field)
        {
            parameters = $"{type} value";
            condition = "value";
        }
        return $$"""
            namespace Recovered
            {
                public sealed class {{name}}
                {
                    public {{type}} Amount => {{Math.Abs(delta)}};

                    public bool CanUpdate({{type}} condition) => condition {{relation}} 0;

                    public bool CanUpdateFromZeroFlag(bool zero)
                    {
                        if (zero)
                        {
                            return CanUpdate(0);
                        }
                        return CanUpdate(1);
                    }

                    public {{type}} Advance({{type}} value) => unchecked(({{type}})(value {{change}} Amount));

                    public {{type}} Update({{parameters}})
                    {
                        if (!CanUpdate({{condition}}))
                        {
                            return value;
                        }
                        return Advance(value);
                    }
                }
            }
            """;
    }
}
