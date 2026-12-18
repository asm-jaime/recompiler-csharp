namespace NesRecompiler;

internal sealed partial class ProgramTableSplit
{
    private byte[][] SharedWindow()
    {
        var upper = Menu[16384..];
        if (Banks < 4 || Word(upper[^4..]) < 0xC000)
        {
            return [];
        }
        for (var bank = 1; bank < Banks; bank++)
        {
            if (!Program.Slice(bank * BankSize + 16384, 16384).SequenceEqual(upper))
            {
                return [];
            }
        }
        var reset = Word(upper[^4..]) - 0xC000;
        if (upper[reset..] is [0x4C, _, >= 0xC0, 0x4C, _, < 8, 0x4C, _, >= 0xC0, ..])
        {
            return BankedApplications(upper);
        }
        if (upper[reset..] is not [0x78, 0xD8, 0xA9, 0, 0x8D, 0, 0x80, 0x8D, 0, 0x20, 0x8D, 1, 0x20, ..])
        {
            return [];
        }
        var display = -1;
        for (var position = reset; position + 28 <= upper.Length && position < reset + 512; position++)
        {
            var code = upper[position..];
            if (code is [0xA9, >= 128, 0x8D, 0, 0x20, 0xA9, 0x1E, 0x8D, 1, 0x20, ..])
            {
                display = position;
            }
            if (display < 0 || code is not [0xE0, 8, 0xD0, 18, 0xA2, _, 0x20, _, _, 0xCA, 0xD0, 0xFA,
                0xA5, var cursor, 0xD0, 3, 0x4C, _, >= 0xC0, 0x4C, _, >= 0xC0, 0xE0, 16, 0xD0, _, 0xA5, var read, ..]
                || read != cursor)
            {
                continue;
            }
            var games = new byte[2][];
            for (var choice = 0; choice < games.Length; choice++)
            {
                var program = Program.ToArray();
                for (var index = 16384; index < program.Length; index += BankSize)
                {
                    var start = program.AsSpan(index + display);
                    start[0] = 0xA9;
                    start[1] = (byte)choice;
                    start[2] = 0x85;
                    start[3] = cursor;
                    code.Slice(16 + choice * 3, 3).CopyTo(start[4..]);
                }
                games[choice] = new GameImage().Create(241, Vertical, program, []);
            }
            return games;
        }
        return [];
    }

    private byte[][] BankedApplications(ReadOnlySpan<byte> upper)
    {
        for (var index = 0; index + 9 <= upper.Length; index++)
        {
            var code = upper[index..];
            if (code is not [0x20, _, >= 0xC0, 0x20, _, >= 0xC0, 0x4C, 0, 0x80, ..])
            {
                continue;
            }
            var select = upper[(Word(code[1..]) - 0xC000)..];
            if (select is not [0xA9, var bank, 0x85, _, 0x20, _, >= 0xC0, 0x20, _, >= 0xC0, ..] ||
                bank >= Banks || upper[(Word(select[5..]) - 0xC000)..] is not [0x8D, _, 0x80, 0x60, ..])
            {
                continue;
            }
            var menu = Program.Slice(bank * BankSize, 512);
            for (var scan = 0; scan + 23 <= menu.Length; scan++)
            {
                var input = menu[scan..];
                if (input is not [0xA5, _, 0xC9, _, 0xD0, 3, 0x4C, _, >= 0x80, 0xC9, _, 0xD0, 3,
                        0x4C, _, _, 0xC9, _, 0xD0, 3, 0x4C, _, >= 0x80 and < 0xC0, ..] ||
                    Word(input[7..]) != Word(input[14..]))
                {
                    continue;
                }
                var target = Word(input[21..]) - 0x8000;
                var branch = Program[(bank * BankSize + target)..];
                if (branch is not [0xA5, _, 0xC9, _, 0xD0, 3, 0x4C, _, >= 0x80, 0x20, _, >= 0xC0,
                    0x4C, _, >= 0x80, ..] || target > 16384 - 15)
                {
                    return [];
                }
                var first = Program.ToArray();
                var second = Program.ToArray();
                branch.Slice(6, 3).CopyTo(first.AsSpan(bank * BankSize));
                var address = target + 9;
                byte[] enter = [0x4C, (byte)address, (byte)(0x80 | (address >> 8))];
                enter.CopyTo(second, bank * BankSize);
                return [new GameImage().Create(241, Vertical, first, []),
                    new GameImage().Create(241, Vertical, second, [])];
            }
        }
        return [];
    }
}
