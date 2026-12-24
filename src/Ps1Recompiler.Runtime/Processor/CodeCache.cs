using System.Buffers.Binary;

namespace Ps1Recompiler.Runtime.Processor;

public sealed class CodeCache(byte[] ram, byte[] bios)
{
    private const uint SegmentMask = 0x1FFFFFFF;
    private const uint BiosStart = 0x1FC00000;
    private readonly Block?[] ramBlocks = new Block?[ram.Length / 4];
    private readonly Block?[] biosBlocks = new Block?[bios.Length / 4];
    private readonly Dictionary<uint, List<Block>> versions = [];
    private readonly Dictionary<uint, Func<Cpu, uint?>> hooks = [];
    private readonly BlockBuilder builder = new();
    private readonly CodeFingerprint fingerprint = new();

    private int longest = BlockBuilder.MaximumWords;

    public bool Overwritten { get; set; }

    public byte[] CoveredWords { get; } = new byte[ram.Length / 4];

    public event Action<BlockPlan> Compiled = delegate { };

    public int CompiledFromDisc { get; private set; }

    public int CompiledOnDemand { get; private set; }

    public void Add(uint address, int length, int cost, ulong fingerprint, Func<Cpu, uint> run, bool loops = false)
    {
        Versions(address).Add(new Block(address, length, fingerprint, cost, run, true, loops));
        longest = Math.Max(longest, length);
        CompiledFromDisc++;
    }

    public void Hook(uint address, Func<Cpu, uint?> action)
    {
        hooks.Add(address & SegmentMask, action);
    }

    public Block Find(uint address)
    {
        var physical = address & SegmentMask;
        Block? block = null;
        if (physical < 0x800000)
        {
            block = ramBlocks[(physical & (uint)ram.Length - 1) >> 2];
        }
        else if (physical - BiosStart < bios.Length)
        {
            block = biosBlocks[physical - BiosStart >> 2];
        }

        if (block is not null && block.Address == address)
        {
            return block;
        }

        return Prepare(address);
    }

    public void Invalidate(uint physical)
    {
        var word = (int)(physical >> 2);
        CoveredWords[word] = 0;
        for (var start = Math.Max(0, word - longest); start <= word; start++)
        {
            if (ramBlocks[start] is { } block && start + block.Length > word)
            {
                ramBlocks[start] = null;
                Overwritten = true;
            }
        }
    }

    public uint? ReadWord(uint address)
    {
        var physical = address & SegmentMask;
        if (physical < 0x800000)
        {
            return BinaryPrimitives.ReadUInt32LittleEndian(ram.AsSpan((int)physical & ram.Length - 1));
        }

        if (physical - BiosStart < bios.Length)
        {
            return BinaryPrimitives.ReadUInt32LittleEndian(bios.AsSpan((int)(physical - BiosStart)));
        }

        return null;
    }

    private Block Prepare(uint address)
    {
        if ((address & 3) != 0 || ReadWord(address) is null)
        {
            throw new InvalidOperationException($"The game jumped to {address:X8}, which holds no program code.");
        }

        var candidates = Versions(address);
        var block = candidates.Find(candidate => Matches(candidate) && !IsHookedInside(candidate));
        if (block is null)
        {
            var plan = builder.Build(address, ReadWord);
            block = new Block(address, plan.Words.Length, fingerprint.Compute(plan.Words), plan.Cost, plan.Body.Compile(), false);
            candidates.Add(block);
            CompiledOnDemand++;
            Compiled(plan);
        }

        var physical = address & SegmentMask;
        if (hooks.TryGetValue(physical, out var hook))
        {
            var original = block.Run;
            block = block with { Run = cpu => hook(cpu) ?? original(cpu) };
        }

        if (physical >= BiosStart)
        {
            biosBlocks[physical - BiosStart >> 2] = block;
            return block;
        }

        var first = (int)(physical & (uint)ram.Length - 1) >> 2;
        ramBlocks[first] = block;
        for (var index = first; index < first + block.Length && index < CoveredWords.Length; index++)
        {
            CoveredWords[index] = 1;
        }

        return block;
    }

    private bool IsHookedInside(Block block)
    {
        var start = block.Address & SegmentMask;
        return block.Loops && hooks.ContainsKey(start) ||
            block.Cost == 0 && hooks.Keys.Any(address => address > start && address < start + (uint)block.Length * 4);
    }

    private bool Matches(Block block)
    {
        var value = CodeFingerprint.Seed;
        for (var index = 0; index < block.Length; index++)
        {
            if (ReadWord(block.Address + (uint)index * 4) is not { } word)
            {
                return false;
            }

            value = fingerprint.Append(value, word);
        }

        return value == block.Fingerprint;
    }

    private List<Block> Versions(uint address)
    {
        if (!versions.TryGetValue(address, out var found))
        {
            found = [];
            versions.Add(address, found);
        }

        return found;
    }
}
