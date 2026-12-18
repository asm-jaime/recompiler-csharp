using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class FkGraphicsMenu
{
    private const int PageSize = 8192;

    public byte[][] Extract(ReadOnlySpan<byte> program)
    {
        if (program.Length < 64 * PageSize)
        {
            return [];
        }
        var menu = program.Slice(63 * PageSize, PageSize);
        ReadOnlySpan<byte> transfer = [0xA5, 0x69, 0x8D, 0xF0, 0x50, 0xA9, 6, 0x8D, 0, 0x80, 0xA9, 0, 0x8D, 1, 0x80,
            0xA5, 0x6B, 0x4A, 0x8D, 0xF1, 0x50, 0xA5, 0x6D, 0x8D, 0xF2, 0x50, 0xA5, 0x86, 0x29, 0x80,
            0x0A, 0x2A, 0x8D, 0, 0xA0];
        if (menu.IndexOf(transfer) < 0)
        {
            return [];
        }
        var count = Count(menu);
        if (count < 2)
        {
            return [];
        }
        for (var offset = 0; offset + 46 <= menu.Length; offset++)
        {
            var code = menu[offset..];
            if (code is not [0xA5, _, 0x18, 0x65, 0xB5, 0xAA, 0xBD, _, >= 0xE0, 0x85, 0xE4,
                0xA9, 0, 0x85, 0xE5, 6, 0xE4, 0x26, 0xE5, 6, 0xE4, 0x26, 0xE5, 6, 0xE4, 0x26, 0xE5,
                0xA9, var low, 0x18, 0x65, 0xE4, 0x85, 6, 0xA9, >= 0xE0 and var high, 0x65, 0xE5, 0x85, 7,
                0xA0, 0, 0xB1, 6, 0x85, 0x80, ..])
            {
                continue;
            }
            var order = BinaryPrimitives.ReadUInt16LittleEndian(code[7..]) - 0xE000;
            var table = low + ((high - 0xE0) << 8);
            if (order + count > menu.Length || table + count * 8 > menu.Length)
            {
                return [];
            }
            return Selections(program, menu.Slice(order, count), menu[table..]);
        }
        return [];
    }

    private int Count(ReadOnlySpan<byte> menu)
    {
        for (var index = 0; index + 16 <= menu.Length; index++)
        {
            var code = menu[index..];
            if (code is [0xA5, _, 0xAA, 0xBD, _, >= 0xE0, 0x85, 0xB5, 0xAD, _, >= 0xE0, 0x38, 0xE5, 0xB5, 0x85, _, ..])
            {
                return menu[BinaryPrimitives.ReadUInt16LittleEndian(code[9..]) - 0xE000];
            }
        }
        return 0;
    }

    private byte[][] Selections(ReadOnlySpan<byte> program, ReadOnlySpan<byte> order, ReadOnlySpan<byte> table)
    {
        var seen = new HashSet<byte>();
        var games = new List<byte[]>();
        foreach (var slot in order)
        {
            if (slot >= order.Length || !seen.Add(slot))
            {
                return [];
            }
            var row = table.Slice(slot * 8, 8);
            var pages = row[1] switch
            {
                2 => 16,
                4 => 4,
                5 => 2,
                _ => 0
            };
            var graphics = row[4] & 7;
            var copies = graphics switch
            {
                1 => 16,
                2 => 8,
                4 => 4,
                5 => 2,
                6 => 1,
                _ => 0
            };
            var bank = row[5];
            var first = ((row[3] & 0x70) << 1) | (row[4] >> 3);
            if (pages == 0 || copies == 0 || row[2] != 0 || bank % pages != 0 || bank + pages - 1 != row[0] ||
                (bank + pages) * PageSize > program.Length || (first + copies) * PageSize > program.Length)
            {
                return [];
            }
            var code = program.Slice(bank * PageSize, pages * PageSize);
            var reset = BinaryPrimitives.ReadUInt16LittleEndian(code[^4..]);
            if (reset is < 0x8000 or >= 0xFFFA)
            {
                return [];
            }
            var mapper = (pages, copies) switch
            {
                (<= 4, 1) => 0,
                (<= 4, <= 4) => 3,
                _ => 4
            };
            games.Add(new GameImage().Create(mapper, (row[6] & 128) == 0, code,
                program.Slice(first * PageSize, copies * PageSize)));
        }
        return games.ToArray();
    }
}
