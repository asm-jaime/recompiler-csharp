namespace NesRecompiler;

internal sealed partial class ParallelLaunchSplit
{
    private byte[][] CursorSettings(ReadOnlySpan<byte> menu)
    {
        for (var start = 0; start + 73 <= menu.Length; start++)
        {
            var code = menu[start..];
            if (code is not [0xA9, _, 0x85, 0, 0xA9, _, 0x85, 1, 0xA4, var cursor, 0xB1, 0, 0x8D, 1, 4,
                0xA2, _, 0x86, 0, 0xA9, _, 0x85, 1, 0xA4, var selection, 0xB1, 0, 0x0A, 0xA8,
                0xB9, _, _, 0x8D, 6, 4, 0xB9, _, _, 0x8D, 7, 4, 0xB9, _, _, 0x8D, 9, 4, 0xB9, _, _,
                0x8D, 10, 4, 0x98, 0xAA, 0xBC, _, _, 0xBD, _, _, 0x8C, 3, 4, 0x8D, 4, 4, 0xC9, 8, 0xB0, 5,
                0xA9, 0x8D, ..] || cursor != selection)
            {
                continue;
            }
            return ReadCursorSettings(menu, code);
        }
        return [];
    }

    private byte[][] ReadCursorSettings(ReadOnlySpan<byte> menu, ReadOnlySpan<byte> code)
    {
        var options = Table(menu, code[1] | code[5] << 8, 256);
        var slots = Table(menu, code[16] | code[20] << 8, 256);
        var registers = Word(code[30..]);
        var targets = Word(code[42..]);
        var handlers = Word(code[56..]);
        var length = registers - handlers;
        if (length is < 4 or > 256 || length % 2 != 0 || targets - registers != length ||
            registers + 1 != Word(code[36..]) || targets + 1 != Word(code[48..]) || handlers + 1 != Word(code[59..]))
        {
            throw new InvalidDataException("Invalid launch columns.");
        }
        var mapped = new MappedGame(cartridge);
        var games = new List<byte[]>();
        var seen = new HashSet<(byte, byte)>();
        for (var index = 0; index < slots.Length; index++)
        {
            var row = slots[index] * 2;
            var option = options[index];
            if (row >= length)
            {
                throw new InvalidDataException("Invalid selector in the cursor table.");
            }
            if (!seen.Add((slots[index], option)))
            {
                continue;
            }
            var register = Word(Table(menu, registers + row, 2));
            var target = Word(Table(menu, targets + row, 2));
            var handler = Word(Table(menu, handlers + row, 2));
            var mapper = mapped.CreateMapper();
            mapper.Write(register, option, 0);
            var game = mapped.Extract(mapper, target);
            var startup = CursorStartup(menu, handler, option);
            startup.AddRange([0x4C, (byte)target, (byte)(target >> 8)]);
            games.Add(new RamLaunch().WithStartup(game, startup.ToArray()));
        }
        return games.ToArray();
    }

    private List<byte> CursorStartup(ReadOnlySpan<byte> menu, ushort handler, byte option)
    {
        if (handler < 2048)
        {
            return [0xA9, option, 0x8D, (byte)handler, (byte)(handler >> 8)];
        }
        var code = menu[(handler & 0x3FFF)..];
        if (code is [9, var mask, 0x8D, var low, var high, 0x60, ..] && high < 8)
        {
            return [0xA9, (byte)(option | mask), 0x8D, low, high];
        }
        if (code is not [0x48, 0xA2, var last, 0xBD, _, _, 0x9D, _, _, 0xCA, 0x10, 0xF7, 0x68, 0xAA,
            0xA9, var page, 0x48, 0xBD, _, _, 0x48, 0x60, ..])
        {
            throw new InvalidDataException("Unknown cursor parameter handler.");
        }
        var source = Table(menu, Word(code[4..]), last + 1);
        var destination = Word(code[7..]);
        if (last > 90 || destination + last >= 2048)
        {
            throw new InvalidDataException("Invalid cursor RAM code.");
        }
        var startup = new List<byte>();
        for (var index = 0; index < source.Length; index++)
        {
            var address = destination + index;
            startup.AddRange([0xA9, source[index], 0x8D, (byte)address, (byte)(address >> 8)]);
        }
        var selector = Table(menu, Word(code[18..]) + option, 1)[0];
        var patch = menu[(((page << 8) + selector + 1) & 0x3FFF)..];
        while (patch is [0xA9, _, 0x8D, _, < 8, ..])
        {
            startup.AddRange(patch[..5]);
            patch = patch[5..];
        }
        if (patch is not [0x60, ..])
        {
            throw new InvalidDataException("Unknown cursor parameter patch.");
        }
        return startup;
    }
}
