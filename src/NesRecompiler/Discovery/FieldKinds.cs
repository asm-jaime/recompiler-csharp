namespace NesRecompiler.Discovery;

public sealed partial class ExecutionMap
{
    private int pointerReads;
    private RamField? loaded;
    private RamField? copySource;
    public List<byte[]> Snapshots { get; } = [];
}

public sealed partial class RamField
{
    private int lastWrite;
    public bool ReadAfterWrite { get; private set; }
    public bool SpriteBuffer { get; private set; }
    public bool Pointer { get; internal set; }
    public bool VideoUpload { get; internal set; }
    public HashSet<int> Sources { get; } = [];
    public long CopyCount { get; internal set; }

    public (string Kind, string Detail) Classify(List<byte[]> frames)
    {
        if (VideoUpload)
        {
            return ("VideoUpload", "load then store to $2007");
        }
        if (SpriteBuffer)
        {
            return ("SpriteBuffer", "OAM DMA");
        }
        if (Pointer)
        {
            return ("Pointer", "indirect address byte");
        }
        if (Sources.Count == 1 && CopyCount == Writers.Values.Sum() && !Sources.Contains(Address))
        {
            return ("Copy", "$" + Sources.Single().ToString("X4"));
        }
        if (Writers.Count >= 4 && ReadAfterWrite)
        {
            return ("Scratch", $"{Writers.Count} writers and same-frame read");
        }
        if (Values.Count == 1)
        {
            return ("Constant", $"{Values.Single():X2}");
        }
        var samples = frames.Skip(FirstFrame - 1).Select(frame => frame[Address]).ToArray();
        var steps = samples.Zip(samples.Skip(1), (before, after) => (sbyte)(after - before)).ToArray();
        if (steps.Length >= 3 && steps[0] is 1 or -1 && steps.All(step => step == steps[0]))
        {
            return ("Timer", $"{steps[0]:+0;-0}/frame");
        }
        var changes = steps.Where(step => step != 0).ToArray();
        if (changes.Length >= 2 && changes.Length * 10 <= steps.Length &&
            changes[0] is 1 or -1 && changes.All(step => step == changes[0]))
        {
            return ("Counter", $"{changes.Length} steps in {steps.Length} intervals");
        }
        var values = samples.Distinct().Order().ToArray();
        if (values.Length is >= 2 and <= 8 && samples.Length >= values.Length * 3)
        {
            return ("State", string.Join(",", values.Select(value => value.ToString("X2"))));
        }
        return ("Unknown", "");
    }
}
