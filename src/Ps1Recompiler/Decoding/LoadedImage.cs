namespace Ps1Recompiler;

public sealed class LoadedImage : ICodeImage
{
    private readonly SortedDictionary<uint, uint> words = [];
    private readonly SortedSet<uint> entries = [];

    public IReadOnlyCollection<uint> Entries => entries;

    public int Length => words.Count;

    public bool Contains(uint address)
    {
        return words.ContainsKey(address);
    }

    public uint? ReadWord(uint address)
    {
        if (words.TryGetValue(address, out var word))
        {
            return word;
        }

        return null;
    }

    public bool Accepts(IReadOnlyDictionary<uint, uint> added)
    {
        return added.All(pair => !words.TryGetValue(pair.Key, out var word) || word == pair.Value);
    }

    public void Add(IReadOnlyDictionary<uint, uint> added, IEnumerable<uint> starts)
    {
        foreach (var (address, word) in added)
        {
            words[address] = word;
        }

        entries.UnionWith(starts);
    }
}
