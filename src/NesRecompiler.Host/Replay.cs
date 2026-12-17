using NesRecompiler.Runtime;

namespace NesRecompiler.Host;

public sealed record Replay(int Frames, Dictionary<int, byte> Changes)
{
    public Dictionary<int, SuborKeys> Keyboard { get; } = [];
    public Dictionary<int, byte> Second { get; } = [];
    public HashSet<int> Resets { get; } = [];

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
        if (pair[1] == "reset")
        {
            if (!Resets.Add(frame))
            {
                throw new FormatException($"Duplicate reset at frame {frame}.");
            }
            return;
        }
        var pads = pair[1].Split(',');
        if (pads.Length > 3 || !Changes.TryAdd(frame, Convert.ToByte(pads[0], 16)))
        {
            throw new FormatException($"Invalid input change {item}");
        }
        Second[frame] = pads.Length switch { >= 2 => Convert.ToByte(pads[1], 16), _ => 0 };
        if (pads.Length == 3)
        {
            Keyboard[frame] = SuborKeys.Parse(pads[2]);
        }
    }
}

public sealed class InputLog(TextWriter output)
{
    private (byte, byte, SuborKeys)? previous;

    public void Capture(DendyConsole console)
    {
        if (console.ResetPressed)
        {
            output.WriteLine($"{console.Frame + 1}=reset");
        }
        var pads = (console.PlayerOne, console.PlayerTwo, console.Keys);
        if (previous != pads)
        {
            output.WriteLine($"{console.Frame + 1}={pads.PlayerOne:X2},{pads.PlayerTwo:X2}{pads.Keys.InputSuffix}");
            previous = pads;
        }
    }
}
