namespace NesRecompiler;

internal sealed partial class ProgramTableSplit
{
    private byte[][] StudyDirectory()
    {
        for (var index = 0; index + 32 <= Menu.Length; index++)
        {
            var code = Menu[index..];
            if (code is [0xA9, 0xFF, 0x8D, _, 1, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0x20, _, >= 0x80,
                0xAC, var cursor, 1, 0xB9, _, >= 0x80, 0x20, _, >= 0x80, 0xAC, var read, 1, 0xB9, _, >= 0x80, ..]
                && cursor == read)
            {
                return GraphicsDirectory(index, cursor);
            }
            if (code is [0xC9, var first, 0x90, >= 128, 0xC9, var end, 0xB0, >= 128,
                    0x8D, _, 0x7F, 0x38, 0xE9, var subtract, 0x85, var key, ..] &&
                first == subtract && end - first is >= 2 and <= 64)
            {
                return LetterDirectory(index + 8, first, end, key);
            }
        }
        return [];
    }

    private byte[][] GraphicsDirectory(int index, byte cursor)
    {
        var code = Menu.Slice(index, Math.Min(160, Menu.Length - index));
        var setup = Menu[(Word(code[23..]) & 32767)..];
        if (setup is not [0xA0, 0, 0x8C, 0, 0x20, 0x8C, 1, 0x20, 0xA2, 0, 0xBD, _, >= 0x80, 0x9D, 0,
            var page, 0xE8, 0xD0, 0xF7, 0x20, 0, var target, 0x60, ..] || page != target)
        {
            return [];
        }
        var patterns = Menu[(Word(setup[11..]) & 32767)..];
        var offset = code.IndexOf((ReadOnlySpan<byte>)[0xAE, cursor, 1, 0xBD]);
        if (offset < 0 || offset + 27 > code.Length)
        {
            return [];
        }
        var columns = code[(offset + 3)..];
        var table = Word(columns[1..]) - 32768;
        var count = Word(columns[7..]) - 32768 - table;
        if (table < 0 || count is < 2 or > 64 || table + count * 4 > BankSize ||
            !CopiesLauncher(columns[24..], cursor))
        {
            return [];
        }
        for (var column = 0; column < 4; column++)
        {
            var load = columns[(column * 6)..];
            if (load is not [0xBD, _, _, 0x8D, var store, 1, ..] || store != cursor + column + 1 ||
                Word(load[1..]) != table + 32768 + column * count)
            {
                return [];
            }
        }
        var games = new byte[count][];
        for (var slot = 0; slot < count; slot++)
        {
            var bank = Menu[table + slot];
            var graphics = GraphicsBank(patterns, cursor, slot);
            if (bank == 0 || bank >= Banks || graphics < 0 || graphics >= Banks)
            {
                return [];
            }
            var included = new HashSet<int> { 0, bank, graphics };
            var startup = (ushort)(index + 32768);
            games[slot] = SharedProgram(included,
                [0xA9, (byte)slot, 0x8D, cursor, 1, 0x4C, (byte)startup, (byte)(startup >> 8)]);
        }
        return games;
    }

    private bool CopiesLauncher(ReadOnlySpan<byte> calls, byte cursor)
    {
        for (var offset = 0; offset + 6 <= calls.Length; offset++)
        {
            if (calls[offset..] is not [0x20, _, >= 0x80, 0x4C, 0, < 8 and var page, ..])
            {
                continue;
            }
            var copy = Menu[(Word(calls[(offset + 1)..]) & 32767)..];
            if (copy is [0xA2, 0, 0xBD, _, >= 0x80, 0xC9, 0xEA, 0xF0, 6, 0x9D, 0, var to, 0xE8, 0xD0, 0xF3, 0x60, ..]
                && to == page && Menu[(Word(copy[3..]) & 32767)..] is
                    [0xAD, var bank, 1, 0x8D, 0, 0x80, 0xAD, var read, 1, ..] && bank == cursor + 1 && read == cursor)
            {
                return true;
            }
        }
        return false;
    }

    private int GraphicsBank(ReadOnlySpan<byte> service, byte cursor, int slot)
    {
        if (service is not [0xAC, var read, 1, ..] || read != cursor)
        {
            return -1;
        }
        var code = service[3..];
        while (code is [0xC0, var selected, 0xF0, < 128 and var distance, ..])
        {
            code = code[4..];
            if (selected != slot)
            {
                continue;
            }
            if (distance >= code.Length || code[distance..] is not [0xA9, var bank, 0x8D, 0, 0x80, ..])
            {
                return -1;
            }
            return bank;
        }
        return code switch
        {
            [0xA9, 0, 0x85, _, 0xA9, 0x80, 0x85, _, ..] => 0,
            _ => -1
        };
    }

    private byte[] SharedProgram(HashSet<int> included, byte[] setup)
    {
        var pending = new Queue<int>(included);
        while (pending.TryDequeue(out var bank))
        {
            if (bank != 0)
            {
                DiscoverBanks(Program.Slice(bank * BankSize, BankSize), included, pending);
            }
        }
        var count = included.Count;
        while (included.Select(bank => bank % count).Distinct().Count() != included.Count)
        {
            count++;
        }
        var program = new byte[count * BankSize];
        foreach (var bank in included)
        {
            Program.Slice(bank * BankSize, BankSize).CopyTo(program.AsSpan(bank % count * BankSize));
        }
        var image = new GameImage().Create(241, Vertical, program, [], 0x8000);
        new GameImage().ConfigureInput(image, program);
        return new RamLaunch().WithStartup(image, [0x78, 0xD8, 0xA2, 0xFF, 0x9A, .. setup]);
    }

    private void DiscoverBanks(ReadOnlySpan<byte> code, HashSet<int> included, Queue<int>? pending = null)
    {
        for (var position = 0; position + 5 <= code.Length; position++)
        {
            if (code[position..] is [0xA9, var bank, 0x8D, 0, 0x80, ..] && bank < Banks && included.Add(bank))
            {
                pending?.Enqueue(bank);
            }
        }
    }
}
