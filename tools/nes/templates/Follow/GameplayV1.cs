using System;

public sealed class GameplayV1
{
    private readonly int pad;
    private readonly int actor;
    private readonly int target;

    public GameplayV1(string settings)
    {
        var parts = settings.Split(',');
        if (parts.Length != 3 || parts[0] is not ("1" or "2"))
        {
            throw new ArgumentException("Expected player number and two hexadecimal RAM addresses.");
        }
        pad = int.Parse(parts[0]) - 1;
        actor = Convert.ToInt32(parts[1], 16);
        target = Convert.ToInt32(parts[2], 16);
        if (actor is < 0 or >= 2048 || target is < 0 or >= 2048)
        {
            throw new ArgumentOutOfRangeException(nameof(settings));
        }
    }

    public void OnFrame(int frame, Span<byte> ram, Span<byte> pads)
    {
        if ((pads[pad] & 0xC0) != 0)
        {
            return;
        }
        if (ram[actor] < ram[target])
        {
            pads[pad] |= 0x80;
        }
        else if (ram[actor] > ram[target])
        {
            pads[pad] |= 0x40;
        }
    }
}
