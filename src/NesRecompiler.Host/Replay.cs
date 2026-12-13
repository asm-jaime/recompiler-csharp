namespace NesRecompiler.Host;

public sealed record Replay(int Frames, Dictionary<int, byte> Changes)
{
    public static Replay Parse(string count, IEnumerable<string> changes)
    {
        if (!int.TryParse(count, out var frames) || frames < 1)
        {
            throw new FormatException("Frame count must be positive.");
        }
        var script = new Dictionary<int, byte>();
        foreach (var item in changes)
        {
            var pair = item.Split('=');
            if (pair.Length != 2 || !int.TryParse(pair[0], out var frame) || frame < 1 || frame > frames ||
                !script.TryAdd(frame, Convert.ToByte(pair[1], 16)))
            {
                throw new FormatException($"Invalid input change {item}");
            }
        }
        return new Replay(frames, script);
    }
}
