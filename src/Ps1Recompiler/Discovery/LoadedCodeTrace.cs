using Ps1Recompiler.Runtime;
using Ps1Recompiler.Runtime.Processor;

namespace Ps1Recompiler.Discovery;

public sealed class LoadedCodeTrace(ProgramImage program)
{
    private readonly CodeDiscovery discovery = new();
    private readonly List<LoadedImage> images = [];
    private readonly HashSet<uint> late = [];
    private readonly Dictionary<uint, uint[]> pending = [];

    public IReadOnlyList<LoadedImage> Images => images;

    public IReadOnlySet<uint> ProgramEntries => late;

    public void Run(Ps1Console console, int frames, Action<Ps1Console> prepare)
    {
        console.Code.Compiled += Record;
        while (console.Frame < frames)
        {
            prepare(console);
            console.RunFrame();
            Collect(console.Memory.ToArray());
        }

        console.Code.Compiled -= Record;
    }

    public void Record(BlockPlan plan)
    {
        if (plan.Address >= MemoryImage.Start && plan.Address < 0x80200000)
        {
            pending[plan.Address] = plan.Words;
        }
    }

    public void Collect(byte[] memory)
    {
        if (pending.Count == 0)
        {
            return;
        }

        var image = new MemoryImage(memory);
        var starts = new List<uint>();
        foreach (var (address, words) in pending)
        {
            if (!Holds(image, address, words))
            {
                continue;
            }

            if (Holds(program, address, words))
            {
                late.Add(address);
            }
            else if (!images.Any(known => Holds(known, address, words)))
            {
                starts.Add(address);
            }
        }

        pending.Clear();
        if (starts.Count == 0)
        {
            return;
        }

        var added = new Dictionary<uint, uint>();
        foreach (var address in discovery.FollowLoaded(image, starts, block => Holds(program, block.Address, block.Words)))
        {
            added[address] = image.ReadWord(address)!.Value;
        }

        var target = images.Find(known => known.Accepts(added));
        if (target is null)
        {
            target = new LoadedImage();
            images.Add(target);
        }

        target.Add(added, starts);
    }

    private bool Holds(ICodeImage image, uint address, uint[] words)
    {
        return words.Index().All(word => image.ReadWord(address + (uint)word.Index * 4) == word.Item);
    }
}
