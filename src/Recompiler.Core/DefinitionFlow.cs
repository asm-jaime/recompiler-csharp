namespace Recompiler.Core;

public sealed record Definitions(IReadOnlySet<uint> Sources, bool NeedsInput);

public sealed class DefinitionFlow
{
    private sealed record Frame(uint ReturnAddress, Frame? Parent);
    private sealed record Point(uint Address, Frame? Caller);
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
        switch (site.Kind)
        {
            case EffectKind.Call:
                for (var frame = caller; frame is not null; frame = frame.Parent)
                {
                    if (frame.ReturnAddress == site.Next)
                    {
                        Complete = false;
                        yield break;
                    }
                }
                yield return new Point(site.Target!.Value, new Frame(site.Next, caller));
                yield break;
            case EffectKind.Return:
                if (caller is not null)
                {
                    returns.Add((site.Address, caller.ReturnAddress));
                    yield return new Point(caller.ReturnAddress, caller.Parent);
                }
                yield break;
            case EffectKind.Jump:
                yield return new Point(site.Target!.Value, caller);
                yield break;
            case EffectKind.BranchIfZero or EffectKind.BranchIfNotZero:
                yield return new Point(site.Target!.Value, caller);
                break;
        }
        yield return new Point(site.Next, caller);
    }

    public Definitions ZeroBefore(uint address) => Before(address, site => site.Kind switch
    {
        EffectKind.TestZero or EffectKind.Constant or EffectKind.ChangeRegister or EffectKind.Add => Write.Full,
        EffectKind.Store when site.StoreSetsZero => Write.Full,
        _ => Write.None
    });

    public Definitions RegisterBefore(uint address, string register, int bits) => Before(address, site =>
    {
        if (site.Register != register || site.Kind == EffectKind.Store)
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
