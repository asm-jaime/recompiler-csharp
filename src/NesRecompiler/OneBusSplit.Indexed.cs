namespace NesRecompiler;

internal sealed partial class OneBusSplit
{
    private byte[][] Indexed(ReadOnlySpan<byte> program, ReadOnlySpan<byte> menu, int count)
    {
        ReadOnlySpan<byte> registers = [11, 0x41, 0x1A, 0x20, 0, 0x41, 0x18, 0x20];
        if (menu.IndexOf(registers) < 0)
        {
            return [];
        }
        for (var offset = 0; offset + 60 <= menu.Length; offset++)
        {
            var code = menu[offset..];
            if (code is not [0xA2, 0xFF, 0xE8, 0xBD, _, >= 0xC0, 0x9D, 0, 4, 0xE0, 0x50, 0xD0, 0xF5,
                0xA9, 0, 0x85, 0, 0xA9, >= 0xC0 and var arguments, 0x85, 1, 0xA4, 0x18, 0xB1, 0, 0x8D, 1, 4,
                0xA2, 0, 0x86, 0, 0xA9, >= 0xC0 and var order, 0x85, 1, 0x20, _, >= 0xC0, 0xAD, 0x80, 4, 0x8D, 3, 4,
                0xAD, 0x81, 4, 0x8D, 4, 4, 0xC9, 8, 0xB0, 5, 0xA9, 0x8D, 0x8D, 2, 4, ..])
            {
                continue;
            }
            var setup = menu[(Word(code[4..]) - FixedBank)..];
            var lookup = menu[(Word(code[37..]) - FixedBank)..];
            if (setup is not [0xA9, 0, 0x20, 0, 0, 0xA0, 0, 0xAD, 0x86, 4, 0x91, 0xD8, ..] ||
                lookup is not [0xA2, 0, 0x86, 2, 0x20, _, >= 0xC0, 0xA4, 0x18, 0xB1, 0, 0x0A, 0x0A, 0x0A,
                    0xA8, 0xB1, 2, 0x9D, 0x80, 4, 0xC8, 0xE8, 0xE0, 8, 0xD0, 0xF5, 0x60, ..])
            {
                return [];
            }
            var select = menu[(Word(lookup[5..]) - FixedBank)..];
            if (select is not [0xA9, >= 0xC0 and var page, 0x85, 3, 0xA4, 0x18, 0xB1, 0, 0x29, 0xE0,
                0x4A, 0x4A, 0x4A, 0x4A, 0x4A, 5, 3, 0x85, 3, 0x60, ..] || (page & 7) != 0)
            {
                return [];
            }
            return Rows(program, menu, menu.Slice((order - 0xC0) * 256, count),
                menu.Slice((arguments - 0xC0) * 256, count), menu.Slice((page - 0xC0) * 256, 2048));
        }
        return [];
    }

    private byte[][] Rows(ReadOnlySpan<byte> program, ReadOnlySpan<byte> menu, ReadOnlySpan<byte> order,
        ReadOnlySpan<byte> arguments, ReadOnlySpan<byte> table)
    {
        var games = new List<byte[]>();
        var redirect = EntryOverride(menu);
        for (var index = 0; index < order.Length; index++)
        {
            var row = table.Slice(order[index] * 8, 8);
            var registers = new Registers((byte)(row[6] >> 7), row[4], row[3], (byte)(row[6] & 127), row[2], row[5]);
            var startup = IndexedService(menu, Word(row), arguments[index]);
            if (startup is null)
            {
                return [];
            }
            int? entry = null;
            if (redirect is { } target && target.Slot == row[7])
            {
                entry = target.Address;
            }
            var game = Game(program, registers, startup, entry);
            if (game.Length == 0)
            {
                return [];
            }
            games.Add(game);
        }
        return Unique(games);
    }

    private (byte Slot, int Address)? EntryOverride(ReadOnlySpan<byte> menu)
    {
        for (var offset = 0; offset + 23 <= menu.Length; offset++)
        {
            if (menu[offset..] is [0xAD, 0x87, 4, 0xC9, var slot, 0xD0, 15, 0xA9, 0x4C, 0x8D, 0x47, 4,
                0xA9, var low, 0x8D, 0x48, 4, 0xA9, >= 0x80 and var high, 0x8D, 0x49, 4, 0x60, ..])
            {
                return (slot, low | (high << 8));
            }
        }
        return null;
    }

    private Startup? IndexedService(ReadOnlySpan<byte> menu, int handler, byte argument)
    {
        if (handler < 2048)
        {
            return new Startup([0xA9, argument, 0x8D, (byte)handler, (byte)(handler >> 8)], []);
        }
        if (handler < FixedBank)
        {
            return null;
        }
        var code = menu[(handler - FixedBank)..];
        if (code is not [0x48, 0xA2, var last, 0xBD, _, >= 0xC0, 0x9D, _, < 8, 0xCA, 0x10, 0xF7, 0x68,
            0xAA, 0xA9, >= 0xC0 and var high, 0x48, 0xBD, _, >= 0xC0, 0x48, 0x60, ..])
        {
            return null;
        }
        var source = Word(code[4..]) - FixedBank;
        var address = Word(code[7..]);
        var position = Word(code[18..]) - FixedBank + argument;
        if (source + last >= menu.Length || position >= menu.Length || address + last >= 2048)
        {
            return null;
        }
        var service = menu.Slice(source, last + 1).ToArray();
        var patch = ((high - 0xC0) << 8) + menu[position] + 1;
        while (patch < menu.Length && menu[patch] != 0x60)
        {
            if (menu[patch..] is not [0xA9, var value, 0x8D, _, < 8, ..])
            {
                return null;
            }
            var target = Word(menu[(patch + 3)..]) - address;
            if (target < 0 || target > last)
            {
                return null;
            }
            service[target] = value;
            patch += 5;
        }
        if (patch >= menu.Length)
        {
            return null;
        }
        return Copy(service, address);
    }
}
