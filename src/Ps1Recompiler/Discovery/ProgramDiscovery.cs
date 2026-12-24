using Ps1Recompiler.Runtime.Processor;

namespace Ps1Recompiler.Discovery;

public sealed class ProgramDiscovery
{
    private readonly JumpTableFinder finder = new();
    private readonly CodeDiscovery discovery = new();

    public ProgramMap Discover(byte[] file)
    {
        return Discover(new ProgramImage(file), []);
    }

    public ProgramMap Discover(ProgramImage image, IEnumerable<uint> late)
    {
        var executed = late.ToArray();
        return Map(image, discovery.Discover(image, executed), executed.Prepend(image.Entry));
    }

    public ProgramMap Discover(LoadedImage image)
    {
        return Map(image, discovery.Discover(image), image.Entries);
    }

    private ProgramMap Map(ICodeImage image, DiscoveredCode code, IEnumerable<uint> starts)
    {
        var leaders = code.Blocks.Keys.Order().ToArray();
        var tables = new List<JumpTable>();
        var blocks = new SortedDictionary<uint, BasicBlock>();
        for (var index = 0; index < leaders.Length; index++)
        {
            uint? next = null;
            if (index + 1 < leaders.Length)
            {
                next = leaders[index + 1];
            }

            var block = Cut(image, code.Blocks[leaders[index]], next);
            if (block.Ending == Ending.Leave && finder.Find(image, code.Blocks[block.Address], code.Blocks.ContainsKey) is { } table)
            {
                tables.Add(table);
                block = block with { Ending = Ending.Table, Successors = [.. table.Targets.Distinct().Where(code.Blocks.ContainsKey)] };
            }

            blocks.Add(block.Address, block);
        }

        var described = tables.SelectMany(table => Enumerable.Range(0, table.Targets.Length).Select(index => table.Address + (uint)index * 4)).ToHashSet();
        var entries = new HashSet<uint>(code.Functions);
        var reached = blocks.Values.SelectMany(block => block.Successors).ToHashSet();
        entries.UnionWith(starts.Where(start => blocks.ContainsKey(start) && !reached.Contains(start)));
        entries.UnionWith(code.Pointers.Where(pointer => pointer.Any(place => !described.Contains(place))).Select(pointer => pointer.Key));
        foreach (var block in blocks.Values.Where(block => block.Ending == Ending.Leave))
        {
            entries.UnionWith(block.Successors);
        }

        return new ProgramMap(image, blocks, code.Functions.Append(starts.First()).Append(leaders[0]).Distinct(), entries, tables);
    }

    private BasicBlock Cut(ICodeImage image, BlockPlan plan, uint? next)
    {
        var end = plan.Address + (uint)plan.Words.Length * 4;
        var last = new Instruction(plan.Words[^1]);
        var branch = new Instruction(0);
        if (plan.Words.Length > 1)
        {
            branch = new Instruction(plan.Words[^2]);
        }

        var final = end - 4;
        if (branch.IsBranch)
        {
            final = end - 8;
        }

        if (next is { } limit && limit <= final)
        {
            var words = plan.Words[..(int)((limit - plan.Address) / 4)];
            var before = new Instruction(words[^1]);
            if (!before.IsLoad || !new Instruction(image.ReadWord(limit) ?? 0).Reads(before.Target))
            {
                return new BasicBlock(plan.Address, words, Ending.Next, [limit]) { Limit = limit };
            }
        }

        if (!branch.IsBranch)
        {
            var ending = Ending.Next;
            if (last is { Operation: 16, Source: not 0 } or { Operation: 0, Function: 12 or 13 } || plan.Words.Length < 64)
            {
                ending = Ending.Leave;
            }

            return new BasicBlock(plan.Address, plan.Words, ending, [end]);
        }

        return Branch(plan, branch, end);
    }

    private BasicBlock Branch(BlockPlan plan, Instruction branch, uint end)
    {
        var address = end - 8;
        return branch switch
        {
            { Operation: 0, Function: 9 } => new BasicBlock(plan.Address, plan.Words, Ending.Leave, [end]),
            { Operation: 0 } => new BasicBlock(plan.Address, plan.Words, Ending.Leave, []),
            { Operation: 3 } => new BasicBlock(plan.Address, plan.Words, Ending.Leave, [end]) { Called = branch.JumpTarget(address) },
            { Operation: 2 } => new BasicBlock(plan.Address, plan.Words, Ending.Next, [branch.JumpTarget(address)]),
            { Operation: 4 } when branch.Source == branch.Target => new BasicBlock(plan.Address, plan.Words, Ending.Next, [branch.BranchTarget(address)]),
            { Operation: 1 } when (branch.Target & 0x1E) == 0x10 => new BasicBlock(plan.Address, plan.Words, Ending.Leave, [end]) { Called = branch.BranchTarget(address) },
            _ => new BasicBlock(plan.Address, plan.Words, Ending.Choice, [branch.BranchTarget(address), end])
        };
    }
}
