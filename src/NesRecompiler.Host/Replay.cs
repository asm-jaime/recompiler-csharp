using NesRecompiler.Runtime;

namespace NesRecompiler.Host;

public sealed record Replay(int Frames, Dictionary<int, byte> Changes)
{
    public Dictionary<int, byte> Second { get; } = [];

    public static Replay Parse(string count, IEnumerable<string> changes)
    {
        if (!int.TryParse(count, out var frames) || frames < 1)
        {
            throw new FormatException("Frame count must be positive.");
        }
        var replay = new Replay(frames, []);
        using var items = changes.GetEnumerator();
        while (items.MoveNext())
        {
            if (items.Current == "--input")
            {
                if (!items.MoveNext())
                {
                    throw new FormatException("Expected a filename after --input.");
                }
                foreach (var line in File.ReadLines(items.Current))
                {
                    replay.Add(line);
                }
            }
            else
            {
                replay.Add(items.Current);
            }
        }
        return replay;
    }

    private void Add(string item)
    {
        var pair = item.Split('=');
        if (pair.Length != 2 || !int.TryParse(pair[0], out var frame) || frame < 1 || frame > Frames)
        {
            throw new FormatException($"Invalid input change {item}");
        }
        var pads = pair[1].Split(',');
        if (pads.Length > 2 || !Changes.TryAdd(frame, Convert.ToByte(pads[0], 16)))
        {
            throw new FormatException($"Invalid input change {item}");
        }
        Second[frame] = pads.Length switch { 2 => Convert.ToByte(pads[1], 16), _ => 0 };
    }
}

public sealed class InputLog(TextWriter output)
{
    private (byte, byte)? previous;

    public void Capture(DendyConsole console)
    {
        var pads = (console.PlayerOne, console.PlayerTwo);
        if (previous != pads)
        {
            output.WriteLine($"{console.Frame + 1}={pads.PlayerOne:X2},{pads.PlayerTwo:X2}");
            previous = pads;
        }
    }
}
