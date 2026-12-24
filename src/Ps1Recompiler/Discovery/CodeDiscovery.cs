using Ps1Recompiler.Runtime.Processor;

namespace Ps1Recompiler.Discovery;

public sealed class CodeDiscovery
{
    private const uint ReturnInstruction = 0x03E00008;
    private readonly BlockBuilder builder = new();

    public DiscoveredCode Discover(ProgramImage image, IEnumerable<uint> late)
    {
        var blocks = new SortedDictionary<uint, BlockPlan>();
        var rejected = new HashSet<uint>();
        Follow(image, [image.Entry], blocks, rejected);
        var starts = FunctionStarts(image).ToArray();
        Follow(image, starts, blocks, rejected);
        int before;
        do
        {
            before = blocks.Count;
            Follow(image, Pointers(image, blocks).Select(pointer => pointer.Value), blocks, rejected);
        }
        while (blocks.Count != before);
        Follow(image, late, blocks, rejected);
        var functions = starts.Concat(blocks.Values.SelectMany(Calls)).Where(blocks.ContainsKey).ToHashSet();
        return new DiscoveredCode(blocks, functions, Pointers(image, blocks).ToLookup(pointer => pointer.Value, pointer => pointer.Place));
    }

    public DiscoveredCode Discover(LoadedImage image)
    {
        var blocks = new SortedDictionary<uint, BlockPlan>();
        FollowTables(image, image.Entries, blocks);
        var functions = image.Entries.Where(address => IsPrologue(image.ReadWord(address))).Concat(blocks.Values.SelectMany(Calls)).Where(blocks.ContainsKey).ToHashSet();
        return new DiscoveredCode(blocks, functions, Array.Empty<uint>().ToLookup(value => value));
    }

    public IReadOnlySet<uint> FollowLoaded(ICodeImage image, IEnumerable<uint> starts, Func<BlockPlan, bool> isKnown)
    {
        var blocks = new SortedDictionary<uint, BlockPlan>();
        var words = new HashSet<uint>();
        foreach (var table in FollowTables(image, starts, blocks))
        {
            words.UnionWith(Enumerable.Range(0, table.Targets.Length).Select(index => table.Address + (uint)index * 4));
        }

        foreach (var block in blocks.Values.Where(block => !isKnown(block)))
        {
            words.UnionWith(Enumerable.Range(0, block.Words.Length).Select(index => block.Address + (uint)index * 4).Where(image.Contains));
        }

        return words;
    }

    private List<JumpTable> FollowTables(ICodeImage image, IEnumerable<uint> starts, SortedDictionary<uint, BlockPlan> blocks)
    {
        var finder = new JumpTableFinder();
        var rejected = new HashSet<uint>();
        var tables = new Dictionary<uint, JumpTable>();
        var pending = starts.ToArray();
        while (pending.Length > 0)
        {
            Follow(image, pending, blocks, rejected);
            var found = blocks.Values.Where(block => !tables.ContainsKey(block.Address))
                .Select(block => (block.Address, Table: finder.Find(image, block, target => IsNear(block.Address, target) && image.Contains(target) && IsPlausible(image, target))))
                .Where(entry => entry.Table is not null).ToArray();
            foreach (var (address, table) in found)
            {
                tables.Add(address, table!);
            }

            pending = found.SelectMany(entry => entry.Table!.Targets).ToArray();
        }

        return [.. tables.Values];
    }

    private bool IsNear(uint address, uint target)
    {
        return Math.Abs((long)address - target) < 0x10000;
    }

    private bool IsPrologue(uint? word)
    {
        return word is { } value && value >> 16 == 0x27BD && (short)value < 0;
    }

    private void Follow(ICodeImage image, IEnumerable<uint> starts, SortedDictionary<uint, BlockPlan> blocks, HashSet<uint> rejected)
    {
        var pending = new Stack<uint>(starts);
        while (pending.TryPop(out var address))
        {
            if (!image.Contains(address) || blocks.ContainsKey(address) || rejected.Contains(address))
            {
                continue;
            }

            if (!IsPlausible(image, address))
            {
                rejected.Add(address);
                continue;
            }

            var plan = builder.Build(address, image.ReadWord);
            blocks.Add(address, plan);
            foreach (var next in Successors(plan))
            {
                pending.Push(next);
            }
        }
    }

    private IEnumerable<uint> Calls(BlockPlan plan)
    {
        if (plan.Words.Length > 1 && new Instruction(plan.Words[^2]) is { Operation: 3 } call)
        {
            yield return call.JumpTarget(plan.Address + (uint)(plan.Words.Length - 2) * 4);
        }
    }

    private IEnumerable<uint> Successors(BlockPlan plan)
    {
        var end = plan.Address + (uint)plan.Words.Length * 4;
        if (plan.Words.Length < 2 || !new Instruction(plan.Words[^2]).IsBranch)
        {
            yield return end;
            yield break;
        }

        var branch = new Instruction(plan.Words[^2]);
        var address = end - 8;
        switch (branch.Operation)
        {
            case 0:
                if (branch.Function == 9)
                {
                    yield return end;
                }

                break;
            case 2:
                yield return branch.JumpTarget(address);
                break;
            case 3:
                yield return branch.JumpTarget(address);
                yield return end;
                break;
            default:
                yield return branch.BranchTarget(address);
                yield return end;
                break;
        }
    }

    private IEnumerable<uint> FunctionStarts(ProgramImage image)
    {
        for (var address = image.Start; address < image.End; address += 4)
        {
            if (image.ReadWord(address) != ReturnInstruction)
            {
                continue;
            }

            var next = address + 8;
            while (image.ReadWord(next) == 0)
            {
                next += 4;
            }

            if (IsPrologue(image.ReadWord(next)))
            {
                yield return next;
            }
        }
    }

    private List<(uint Place, uint Value)> Pointers(ProgramImage image, SortedDictionary<uint, BlockPlan> blocks)
    {
        var covered = new HashSet<uint>();
        foreach (var block in blocks.Values)
        {
            for (var index = 0; index < block.Words.Length; index++)
            {
                covered.Add(block.Address + (uint)index * 4);
            }
        }

        var first = blocks.Keys.First();
        var last = blocks.Keys.Last();
        var found = new List<(uint Place, uint Value)>();
        for (var address = image.Start; address < image.End; address += 4)
        {
            if (!covered.Contains(address) && image.ReadWord(address) is { } value && value >= first && value <= last && image.Contains(value))
            {
                found.Add((address, value));
            }
        }

        return found;
    }

    private bool IsPlausible(ICodeImage image, uint address)
    {
        for (var count = 0; count < BlockBuilder.MaximumWords; count++)
        {
            if (image.ReadWord(address) is not { } word || !IsKnown(new Instruction(word)))
            {
                return false;
            }

            if (new Instruction(word).IsBranch)
            {
                return image.ReadWord(address + 4) is { } delayed && IsKnown(new Instruction(delayed)) && !new Instruction(delayed).IsBranch;
            }

            address += 4;
        }

        return true;
    }

    private bool IsKnown(Instruction instruction)
    {
        return instruction.Operation switch
        {
            0 => instruction.Function is 0 or 2 or 3 or 4 or 6 or 7 or 8 or 9 or 12 or 13 or (>= 16 and <= 19) or (>= 24 and <= 27) or (>= 32 and <= 39) or 42 or 43,
            1 => instruction.Target is 0 or 1 or 16 or 17,
            >= 2 and <= 15 => true,
            16 => instruction.Source is 0 or 4 or 16,
            18 => instruction.Source is 0 or 2 or 4 or 6 or >= 16,
            >= 32 and <= 38 or >= 40 and <= 43 or 46 or 50 or 58 => true,
            _ => false
        };
    }
}
