namespace NesRecompiler;

internal sealed class JySwitch
{
    public byte[][] Extract(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, bool vertical)
    {
        var initial = -1;
        var prompt = -1;
        var key = -1;
        for (var position = 0; position + 12 <= program.Length; position++)
        {
            var code = program[position..];
            if (code is [0xA2, 0, 0xAD, 0, 0x50, 0x29, 0x40, 0xD0, 1, 0xE8, 0x86, var choice, ..])
            {
                if (initial >= 0)
                {
                    return [];
                }
                initial = position + 2;
                key = choice;
            }
            if (code is [0xA0, 0, 0xAD, 0, 0x50, 0x10, 21, 0x29, 0x40, 0xD0, 9, 0xC8, 0x84, var first,
                0xA9, var left, 0x8D, var low, var high, 0x60, 0x84, var second, 0xA9, var right,
                0x8D, var target, var page, 0x60, ..] && first == key && second == first &&
                low == target && high == page && left != right)
            {
                if (prompt >= 0)
                {
                    return [];
                }
                prompt = position + 2;
            }
        }
        if (initial < 0 || prompt < 0 || program[^3] < 0x80 ||
            program[^3] == 0xFF && program[^4] >= 0xFA)
        {
            return [];
        }
        var games = new List<byte[]>();
        foreach (byte setting in new byte[] { 0x80, 0xC0 })
        {
            var code = program.ToArray();
            byte[] read = [0xA9, setting, 0xEA];
            read.CopyTo(code, initial);
            read.CopyTo(code, prompt);
            games.Add(new GameImage().Create(211, vertical, code, characters));
        }
        return games.ToArray();
    }
}
