namespace Recompiler.Core;

public sealed record RegisterUpdate(InstructionEffect Load, InstructionEffect Change, InstructionEffect Store);

public sealed class RegisterUpdateRecovery : IAnalysisPass<EffectGraph, RegisterUpdate>
{
    public IEnumerable<RegisterUpdate> Discover(EffectGraph graph)
    {
        foreach (var load in graph.Sites)
        {
            if (load is not { Kind: EffectKind.TestZero, Field: { } field, Register: { } register })
            {
                continue;
            }
            var next = graph.At(load.Next);
            bool? carry = null;
            if (next is { Kind: EffectKind.PrepareCarry })
            {
                carry = next.Carry;
                next = graph.At(next.Next);
            }
            if (next is not { Kind: EffectKind.ChangeRegister } change || change.Register != register ||
                change.RegisterBits != field.Bits || change.Carry != carry || change.Delta == 0 ||
                graph.At(change.Next) is not { Kind: EffectKind.Store } store ||
                store.Field != field || store.Register != register || store.RegisterBits != field.Bits)
            {
                continue;
            }
            yield return new RegisterUpdate(load, change, store);
        }
    }
}

public sealed class RegisterUpdateSource(RegisterUpdate update)
{
    public string Write(string name)
    {
        var type = update.Change.RegisterBits switch
        {
            8 => "byte",
            16 => "ushort",
            32 => "uint",
            _ => throw new NotSupportedException()
        };
        var operation = update.Change.Delta switch { > 0 => "+", _ => "-" };
        return $$"""
            namespace Recovered
            {
                public sealed class {{name}}
                {
                    public readonly record struct Change({{type}} Before, {{type}} After);

                    public event System.Action<Change> Calculated = delegate { };
                    public {{type}} OriginalAmount => {{Math.Abs(update.Change.Delta)}};
                    public System.Func<uint, uint> ModifyAmount { private get; set; } = value => value;
                    public {{type}} Amount => checked(({{type}})ModifyAmount(OriginalAmount));

                    public {{type}} Update({{type}} value)
                    {
                        var result = unchecked(({{type}})(value {{operation}} Amount));
                        Calculated(new Change(value, result));
                        return result;
                    }
                }
            }
            """;
    }
}
