using Ps1Recompiler.Runtime.Hardware;

namespace Ps1Recompiler.Host;

public sealed class ButtonScript
{
    private readonly List<(long First, long Last, PadButtons Buttons)> steps = [];

    public ButtonScript(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0 || parts[0].StartsWith('#'))
            {
                continue;
            }

            var range = parts[0].Split('-');
            var first = long.Parse(range[0]);
            var last = first + 5;
            if (range.Length > 1)
            {
                last = long.Parse(range[1]);
            }

            var buttons = PadButtons.None;
            foreach (var name in parts.Skip(1))
            {
                buttons |= Enum.Parse<PadButtons>(name, true);
            }

            steps.Add((first, last, buttons));
        }
    }

    public PadButtons At(long frame)
    {
        var buttons = PadButtons.None;
        foreach (var step in steps)
        {
            if (frame >= step.First && frame <= step.Last)
            {
                buttons |= step.Buttons;
            }
        }

        return buttons;
    }
}
