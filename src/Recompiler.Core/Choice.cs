namespace Recompiler.Core;

public sealed record Choice(InstructionEffect Branch, InstructionEffect WhenZero,
    InstructionEffect WhenNonzero, InstructionEffect Store);

public sealed class ChoiceRecovery : IAnalysisPass<EffectGraph, Choice>
{
    public IEnumerable<Choice> Discover(EffectGraph graph)
    {
        foreach (var branch in graph.Sites)
        {
            if (branch is not { Kind: EffectKind.BranchIfZero or EffectKind.BranchIfNotZero, Target: { } target } ||
                graph.At(branch.Next) is not { Kind: EffectKind.Constant, Literal: not null } fallThrough ||
                graph.At(target) is not { Kind: EffectKind.Constant, Literal: not null } taken ||
                Store(graph, taken.Next) is not { Field: { } field, Register: { } register } store ||
                graph.At(fallThrough.Next) is not { Kind: EffectKind.Jump } jump || jump.Target != taken.Next ||
                fallThrough.Address == taken.Address || fallThrough.Register != register || taken.Register != register ||
                fallThrough.RegisterBits != field.Bits || taken.RegisterBits != field.Bits || field.Index == register)
            {
                continue;
            }
            var flow = new DefinitionFlow(graph, branch.Address, store.Address);
            var definitions = flow.RegisterBefore(taken.Next, register, field.Bits);
            if (definitions.NeedsInput || !definitions.Sources.SetEquals([fallThrough.Address, taken.Address]))
            {
                continue;
            }
            if (taken.Next != store.Address && !Restored(graph, flow, taken.Next, store))
            {
                continue;
            }
            yield return branch.Kind switch
            {
                EffectKind.BranchIfZero => new Choice(branch, taken, fallThrough, store),
                _ => new Choice(branch, fallThrough, taken, store)
            };
        }
    }

    private InstructionEffect? Store(EffectGraph graph, uint join)
    {
        var site = graph.At(join);
        if (site is { Kind: EffectKind.Push })
        {
            var seen = new HashSet<uint>();
            while (site is { Kind: EffectKind.Push or EffectKind.Pop or EffectKind.Constant } && seen.Add(site.Address))
            {
                site = graph.At(site.Next);
            }
        }
        return site switch { { Kind: EffectKind.Store } => site, _ => null };
    }

    private bool Restored(EffectGraph graph, DefinitionFlow flow, uint join, InstructionEffect store)
    {
        var saved = graph.At(join)!;
        var definitions = flow.RegisterBefore(store.Address, store.Register!, store.RegisterBits);
        if (definitions.NeedsInput || definitions.Sources.ToArray() is not [var address] ||
            graph.At(address) is not { Kind: EffectKind.Pop } restore ||
            saved.Register != store.Register || saved.RegisterBits != store.RegisterBits ||
            restore.RegisterBits != store.RegisterBits)
        {
            return false;
        }
        var values = flow.StackBefore(restore.Address);
        return !values.NeedsInput && values.Sources.SetEquals([join]);
    }
}

public sealed class ChoiceSource(Choice choice)
{
    public string Write(string name)
    {
        var type = choice.Store.RegisterBits switch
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
                    public {{type}} WhenZero => {{choice.WhenZero.Literal}};
                    public {{type}} WhenNonzero => {{choice.WhenNonzero.Literal}};

                    public bool UseZeroValue(bool zero) => zero;

                    public {{type}} Update(uint condition)
                    {
                        if (UseZeroValue(condition == 0))
                        {
                            return WhenZero;
                        }
                        return WhenNonzero;
                    }
                }
            }
            """;
    }
}
