namespace Recompiler.Core;

public sealed record Definitions(IReadOnlySet<uint> Sources, bool NeedsInput);

public sealed class DefinitionFlow
{
    private sealed record Saved(uint Address, int Bits, Saved? Previous);
    private sealed record Frame(uint ReturnAddress, Saved? Values, Frame? Parent);
    private sealed record Point(uint Address, Frame? Caller, Saved? Values = null);
    private enum Write { None, Full, Partial, Unknown }

    private readonly EffectGraph graph;
    private readonly Point entry;
    private readonly Dictionary<Point, HashSet<Point>> incoming = [];
    private readonly HashSet<(uint Return, uint Resume)> returns = [];

    public bool Complete { get; private set; } = true;
    public IReadOnlySet<(uint Return, uint Resume)> Returns => returns;

    public DefinitionFlow(EffectGraph graph, uint start, uint? stopBefore = null)
    {
        this.graph = graph;
        entry = new Point(start, null);
        incoming.Add(entry, []);
        var pending = new Queue<Point>();
        pending.Enqueue(entry);
        while (pending.TryDequeue(out var current))
        {
            if (current.Address == stopBefore && current.Caller is null)
            {
                continue;
            }
            if (graph.At(current.Address) is not { } site || site.Kind == EffectKind.Opaque)
            {
                Complete = false;
                continue;
            }
            foreach (var next in Successors(current, site))
            {
                if (incoming.TryAdd(next, []))
                {
                    pending.Enqueue(next);
                }
                incoming[next].Add(current);
            }
        }
    }

    private IEnumerable<Point> Successors(Point current, InstructionEffect site)
    {
        var caller = current.Caller;
        var values = current.Values;
        if ((caller != null || values != null) && site.Kind is EffectKind.Store or EffectKind.Add &&
            site.Field is not { MayAliasStack: false })
        {
            Complete = false;
            yield break;
        }
        switch (site.Kind)
        {
            case EffectKind.Push:
                for (var saved = values; saved != null; saved = saved.Previous)
                {
                    if (saved.Address == site.Address)
                    {
                        Complete = false;
                        yield break;
                    }
                }
                values = new Saved(site.Address, site.RegisterBits, values);
                break;
            case EffectKind.Pop:
                if (values == null || values.Bits != site.RegisterBits)
                {
                    Complete = false;
                    yield break;
                }
                values = values.Previous;
                break;
            case EffectKind.Call:
                for (var frame = caller; frame is not null; frame = frame.Parent)
                {
                    if (frame.ReturnAddress == site.Next)
                    {
                        Complete = false;
                        yield break;
                    }
                }
                yield return new Point(site.Target!.Value, new Frame(site.Next, values, caller));
                yield break;
            case EffectKind.Return:
                if (values != null)
                {
                    Complete = false;
                    yield break;
                }
                if (caller is not null)
                {
                    returns.Add((site.Address, caller.ReturnAddress));
                    yield return new Point(caller.ReturnAddress, caller.Parent, caller.Values);
                }
                yield break;
            case EffectKind.Jump:
                yield return new Point(site.Target!.Value, caller, values);
                yield break;
            case EffectKind.BranchIfZero or EffectKind.BranchIfNotZero or EffectKind.ConditionalBranch:
                yield return new Point(site.Target!.Value, caller, values);
                break;
        }
        yield return new Point(site.Next, caller, values);
    }

    public Definitions StackBefore(uint address)
    {
        var tops = incoming.Keys.Where(point => point.Address == address).Select(point => point.Values).ToArray();
        var sources = tops.OfType<Saved>().Select(value => value.Address).ToHashSet();
        return new Definitions(sources, !Complete || tops.Length == 0 || tops.Contains(null));
    }

    public Definitions ZeroBefore(uint address) => FlagBefore(address, ConditionFlag.Zero);

    public Definitions FlagBefore(uint address, ConditionFlag flag)
    {
        if (!System.Numerics.BitOperations.IsPow2((uint)flag))
        {
            throw new ArgumentOutOfRangeException(nameof(flag));
        }
        return Before(address, site => (site.WritesFlags & flag) switch
        {
            ConditionFlag.None => Write.None,
            _ => Write.Full
        });
    }

    public Definitions IndexBefore(uint address) => graph.At(address)?.Field switch
    {
        { Index: { } register, IndexBits: > 0 } field => RegisterBefore(address, register, field.IndexBits),
        _ => new Definitions(new HashSet<uint>(), true)
    };

    public Definitions BaseBefore(uint address) => graph.At(address)?.Field switch
    {
        { BaseRegister: { } register, BaseBits: > 0 } field => RegisterBefore(address, register, field.BaseBits),
        _ => new Definitions(new HashSet<uint>(), true)
    };

    public Definitions RegisterBefore(uint address, string register, int bits) => Before(address, site =>
    {
        if (site.Register != register || site.Kind is EffectKind.Store or EffectKind.Push)
        {
            return Write.None;
        }
        if (site.RegisterBits < bits)
        {
            return Write.Partial;
        }
        return Write.Full;
    });

    public Definitions MemoryBefore(uint address, MemoryField field) => Before(address, site =>
    {
        if (site.Kind is EffectKind.Call or EffectKind.Push && field.MayAliasStack)
        {
            return Write.Unknown;
        }
        if (site.Kind == EffectKind.Push)
        {
            return Write.None;
        }
        if (site.Kind is not (EffectKind.Store or EffectKind.Add))
        {
            if (site.Register != null && (site.Register == field.Index || site.Register == field.BaseRegister))
            {
                return Write.Unknown;
            }
            return Write.None;
        }
        if (site.Field == field)
        {
            return Write.Full;
        }
        if (site.Field is { Index: null, BaseRegister: null } other && field is { Index: null, BaseRegister: null } &&
            (other.Offset + other.Bits / 8 <= field.Offset || field.Offset + field.Bits / 8 <= other.Offset))
        {
            return Write.None;
        }
        return Write.Unknown;
    });

    private Definitions Before(uint address, Func<InstructionEffect, Write> classify)
    {
        var sources = new HashSet<uint>();
        var needsInput = !Complete;
        var pending = new Stack<Point>(incoming.Keys.Where(point => point.Address == address));
        var seen = new HashSet<Point>();
        while (pending.TryPop(out var point))
        {
            if (!seen.Add(point))
            {
                continue;
            }
            needsInput |= point == entry;
            foreach (var prior in incoming[point])
            {
                var write = classify(graph.At(prior.Address)!);
                if (write is Write.Full or Write.Partial)
                {
                    sources.Add(prior.Address);
                }
                if (write is Write.None or Write.Partial)
                {
                    pending.Push(prior);
                }
                needsInput |= write == Write.Unknown;
            }
        }
        return new Definitions(sources, needsInput || seen.Count == 0);
    }
}
