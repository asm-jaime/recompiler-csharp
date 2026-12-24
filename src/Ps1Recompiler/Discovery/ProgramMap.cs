using Ps1Recompiler.Runtime.Processor;

namespace Ps1Recompiler.Discovery;

public enum Ending
{
    Next,
    Choice,
    Table,
    Leave
}

public sealed record BasicBlock(uint Address, uint[] Words, Ending Ending, uint[] Successors)
{
    public uint End => Address + (uint)Words.Length * 4;

    public uint? Limit { get; init; }

    public uint? Called { get; init; }
}

public sealed record JumpTable(uint Address, uint Instruction, uint[] Targets);

public sealed record DiscoveredCode(IReadOnlyDictionary<uint, BlockPlan> Blocks, IReadOnlySet<uint> Functions, ILookup<uint, uint> Pointers);

public sealed class ProgramMap(ICodeImage image, IReadOnlyDictionary<uint, BasicBlock> blocks, IEnumerable<uint> functions, IReadOnlySet<uint> entries,
    IReadOnlyList<JumpTable> tables)
{
    private readonly uint[] starts = functions.Where(blocks.ContainsKey).Order().ToArray();

    public ICodeImage Image => image;

    public IReadOnlyDictionary<uint, BasicBlock> Blocks => blocks;

    public IReadOnlyList<uint> Functions => starts;

    public IReadOnlySet<uint> Entries => entries;

    public IReadOnlyList<JumpTable> Tables => tables;

    public uint FunctionOf(uint address)
    {
        var index = Array.BinarySearch(starts, address);
        if (index < 0)
        {
            index = Math.Max(0, ~index - 1);
        }

        return starts[index];
    }
}
