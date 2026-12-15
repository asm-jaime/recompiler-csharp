namespace Recompiler.Core;

public sealed record PairedValue(InstructionEffect Load, InstructionEffect First, InstructionEffect Second)
{
    public string Target =>
        $"pair.ram-{First.Field!.Offset:X}-{Second.Field!.Offset:X}.u{Load.RegisterBits}.value-{Load.Literal}/1";
}

public sealed class PairedValueRecovery : IAnalysisPass<EffectGraph, PairedValue>
{
    public IEnumerable<PairedValue> Discover(EffectGraph graph)
    {
        foreach (var load in graph.Sites)
        {
            if (load is not { Kind: EffectKind.Constant, Register: { } register, Literal: not null } ||
                graph.At(load.Next) is not { Kind: EffectKind.Store, Field: { BaseRegister: null, Index: null } left } first ||
                graph.At(first.Next) is not { Kind: EffectKind.Store, Field: { BaseRegister: null, Index: null } right } second ||
                left.Bits != load.RegisterBits || right.Bits != left.Bits ||
                first.Register != register || second.Register != register ||
                Math.Abs((long)left.Offset - right.Offset) < left.Bits / 8)
            {
                continue;
            }
            yield return new PairedValue(load, first, second);
        }
    }
}

public sealed class PairedValueSource(PairedValue pair)
{
    public string Write(string name)
    {
        var type = pair.Load.RegisterBits switch
        {
            8 => "byte",
            16 => "ushort",
            32 => "uint",
            _ => throw new NotSupportedException()
        };
        return $$"""
            namespace Recovered
            {
                public sealed class {{name}}
                {
                    public {{type}} OriginalValue => {{pair.Load.Literal}};
                    public System.Func<uint, uint> ModifyAmount { private get; set; } = value => value;
                    public {{type}} Value => checked(({{type}})ModifyAmount(OriginalValue));
                }
            }
            """;
    }
}
