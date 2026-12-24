using Ps1Recompiler.Discovery;

namespace Ps1Recompiler;

public sealed class Shape
{
    private readonly Dictionary<uint, List<uint>> sources = [];
    private readonly Dictionary<uint, int> positions = [];
    private readonly Dictionary<uint, uint> dominators = [];

    public Shape(ProgramMap program, uint head, Func<uint, bool> isInside)
    {
        Head = head;
        var order = new List<uint>();
        var seen = new HashSet<uint> { head };
        Follow(head);
        order.Reverse();
        Order = order;
        for (var index = 0; index < order.Count; index++)
        {
            positions.Add(order[index], index);
        }

        foreach (var address in order)
        {
            foreach (var next in program.Blocks[address].Successors.Distinct().Where(next => next == head || positions.ContainsKey(next)))
            {
                if (!sources.TryGetValue(next, out var known))
                {
                    known = [];
                    sources.Add(next, known);
                }

                known.Add(address);
            }
        }

        Loops = sources.ContainsKey(head);
        FindDominators();
        FindExit(program);

        void Follow(uint address)
        {
            foreach (var next in program.Blocks[address].Successors)
            {
                if (isInside(next) && seen.Add(next))
                {
                    Follow(next);
                }
            }

            order.Add(address);
        }
    }

    public uint Head { get; }

    public bool Loops { get; }

    public uint? Exit { get; private set; }

    public IReadOnlyList<uint> Order { get; }

    public IReadOnlyList<uint> Refused { get; private set; } = [];

    public bool Contains(uint address)
    {
        return positions.ContainsKey(address);
    }

    public int EntryCount(uint address)
    {
        return sources[address].Count;
    }

    public IReadOnlyList<uint> Merges(uint address)
    {
        return Order.Where(node => node != Head && node != Exit && sources[node].Count > 1 && dominators[node] == address).ToArray();
    }

    private void FindDominators()
    {
        dominators.Add(Head, Head);
        foreach (var address in Order.Skip(1))
        {
            var parent = sources[address][0];
            foreach (var source in sources[address].Skip(1))
            {
                var other = source;
                while (parent != other)
                {
                    if (positions[parent] > positions[other])
                    {
                        parent = dominators[parent];
                    }
                    else
                    {
                        other = dominators[other];
                    }
                }
            }

            dominators.Add(address, parent);
        }
    }

    private void FindExit(ProgramMap program)
    {
        if (!Loops)
        {
            return;
        }

        var body = new HashSet<uint> { Head };
        var pending = new Stack<uint>(sources[Head]);
        while (pending.TryPop(out var address))
        {
            if (body.Add(address))
            {
                foreach (var source in sources[address])
                {
                    pending.Push(source);
                }
            }
        }

        var exits = body.SelectMany(address => program.Blocks[address].Successors).Where(next => Contains(next) && !body.Contains(next)).Distinct().Order().ToArray();
        if (exits.Length > 0)
        {
            Exit = exits[^1];
            Refused = exits[..^1];
        }
    }
}
