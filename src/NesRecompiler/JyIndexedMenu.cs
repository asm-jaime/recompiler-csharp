using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class JyIndexedMenu
{
    private const int PageSize = 16384;
    private const int RowLength = 5;
    private const int GraphicsGroupSize = 262144;

    public byte[][] Extract(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters)
    {
        var menu = program.Slice(31 * PageSize, PageSize);
        for (var offset = RowLength * 2; offset + 85 <= menu.Length; offset++)
        {
            var code = menu[offset..];
            if (code is not [0x4C, _, 4, 0xA9, 0, 0x85, 0x1D, 0x98, 0x0A, 0x26, 0x1D, 0x0A, 0x26, 0x1D,
                0x85, 0x1C, 0x98, 0x18, 0x65, 0x1C, 0x85, 0x1C, 0xA5, 0x1D, 0x69, 0, 0x85, 0x1D,
                0xA5, 0x1C, 0x18, 0x69, var low, 0x85, 0x1C, 0xA5, 0x1D, 0x69, >= 0xC0 and var high,
                0x85, 0x1D, 0xA0, 0, 0xB1, 0x1C, 0x99, 0x80, 0, 0xC8, 0xC0, 8, 0x90, 0xF6, ..] ||
                code[62..] is not [0xA5, 0x80, 0x0A, 0x8D, 0, 0x85, 9, 1, 0x8D, 1, 0x85, 0xB0, 2, 9, 2,
                    0x8D, 3, 0x85, 0x29, 0xFE, 0x8D, 2, 0x85, ..])
            {
                continue;
            }
            var start = ((high - 0xC0) << 8) | low;
            var length = offset - start;
            if (length is >= RowLength * 2 and <= RowLength * 128 && length % RowLength == 0)
            {
                return Selections(program, characters, menu.Slice(start, length));
            }
        }
        return [];
    }

    private byte[][] Selections(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, ReadOnlySpan<byte> rows)
    {
        var seen = new HashSet<string>();
        var games = new List<byte[]>();
        for (var offset = 0; offset < rows.Length; offset += RowLength)
        {
            var row = rows.Slice(offset, RowLength);
            if (!seen.Add(Convert.ToHexString(row)))
            {
                continue;
            }
            var game = Game(program, characters, row);
            if (game.Length == 0)
            {
                return [];
            }
            games.Add(game);
        }
        if (games.Count < 2)
        {
            return [];
        }
        return games.ToArray();
    }

    private byte[] Game(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, ReadOnlySpan<byte> row)
    {
        var bank = row[0];
        var graphics = row[1];
        var flags = row[2];
        var entry = BinaryPrimitives.ReadUInt16LittleEndian(row[3..]);
        if (entry is < 0x8000 or >= 0xFFFA || (bank & 0x40) != 0 || bank < 128 && (bank & 1) != 0)
        {
            return [];
        }
        var group = ((bank & 32) >> 3) | ((graphics & 96) >> 5) | ((graphics & 128) >> 4);
        var page = ((group & 6) << 4) | (bank & 31);
        var count = 2 - (bank >> 7);
        var window = program.Slice(page * PageSize, count * PageSize);
        var outer = 0x10 | group;
        var graphicsGroup = ((outer & 0x18) >> 2) | (outer & 1);
        var graphicsStart = graphicsGroup * GraphicsGroupSize;
        var pages = SwitchingPages(window, group, entry);
        var code = window;
        var tiles = characters.Slice(graphicsStart + (graphics & 31) * 8192, 8192);
        if (pages > 0)
        {
            if (count != 2 || (page + 2) % pages != 0)
            {
                return [];
            }
            code = program.Slice((page + 2 - pages) * PageSize, pages * PageSize);
            tiles = characters.Slice(graphicsStart, GraphicsGroupSize);
            if (pages == 8 && window.IndexOf(new byte[] { 9, 0x80, 0x8D, 0, 0x90 }) >= 0)
            {
                tiles = tiles[(GraphicsGroupSize / 2)..];
            }
        }
        var vertical = (flags & 3) == 0;
        if (pages == 0 && flags < 2 && group != 3)
        {
            return new GameImage().Create(0, vertical, code, tiles, entry);
        }
        var setup = Setup(group, graphics, flags, code.Length, entry);
        var selected = code.ToArray();
        var reset = Install(selected, entry, setup);
        if (reset == 0)
        {
            return [];
        }
        return new GameImage().Create(90, vertical, selected, tiles, reset);
    }

    private int Install(Span<byte> program, ushort entry, ReadOnlySpan<byte> setup)
    {
        var length = Math.Min(program.Length, 32768);
        var window = program[^length..];
        var interrupt = BinaryPrimitives.ReadUInt16LittleEndian(window[^6..]);
        var irq = BinaryPrimitives.ReadUInt16LittleEndian(window[^2..]);
        var end = length - 6;
        while (end >= setup.Length + 32)
        {
            var fill = window[end - 1];
            var start = end - 1;
            while (start > 0 && window[start - 1] == fill)
            {
                start--;
            }
            if (fill is 0 or 0xFF && end - start >= setup.Length + 32 &&
                (entry % length < start || entry % length >= end) &&
                (interrupt % length < start || interrupt % length >= end) &&
                (irq % length < start || irq % length >= end))
            {
                var position = end - setup.Length - 16;
                setup.CopyTo(window[position..]);
                return 65536 - length + position;
            }
            end = start;
        }
        return 0;
    }

    private int SwitchingPages(ReadOnlySpan<byte> window, int group, int entry)
    {
        if (group == 4)
        {
            return 32;
        }
        var start = (entry - 0x8000) % window.Length;
        var end = Math.Min(window.Length, start + 96);
        for (var position = start; position + 15 <= end; position++)
        {
            var code = window[position..];
            if (code is [0xA9, var first, 0x8D, var left, 0x80, 0xA9, var second, 0x8D, var right, 0x80,
                0xA9, 0x1E, 0x8D, 0, 0xD0, ..] && left is 2 or 3 && (left ^ right) == 1 &&
                (first ^ second) == 1 && (first & 1) == (left & 1))
            {
                return (first | second) switch
                {
                    31 when window.IndexOf(new byte[] { 9, 16, 0xAA, 0x8E, 0, 0x80, 0xE8, 0x8E, 1, 0x80 }) >= 0 => 8,
                    31 => 16,
                    63 => 32,
                    _ => 0
                };
            }
        }
        return 0;
    }

    private byte[] Setup(int group, byte graphics, byte flags, int length, int entry)
    {
        var setup = new List<byte>();
        if (group == 3)
        {
            var alternate = (graphics & 1) != 0;
            byte first = 0;
            byte second = 0;
            if (alternate)
            {
                first = 128;
                second = 5;
            }
            setup.AddRange([0xA9, first, 0x8D, 0, 1, 0xA9, second, 0x8D, 0x90, 1]);
        }
        if ((flags & 128) != 0)
        {
            setup.AddRange([0xA9, (byte)((flags & 0x7C) >> 2), 0x8D, 0xC0, 1]);
        }
        var firstBank = Math.Max(0, length / 8192 - 4);
        for (var index = 0; index < 4; index++)
        {
            setup.AddRange([0xA9, (byte)(firstBank + index), 0x8D, (byte)index, 0x80]);
        }
        setup.AddRange([0xA9, (byte)(flags & 3), 0x8D, 1, 0xD0, 0xA9, 6, 0x8D, 0, 0xD0]);
        if (group == 4)
        {
            setup.AddRange([0x78, 0xD8, 0xA2, 0xFF, 0x9A, 0xA9, 0x85, 0x8D, 1, 0xC0, 0xA9, 0x1E, 0x8D, 0, 0xD0]);
            for (byte page = 0; page < 4; page++)
            {
                setup.AddRange([0xA9, page, 0x8D, page, 0xB0]);
            }
            setup.AddRange([0xA9, 0, 0x8D, 6, 0xC0, 0x8D, 2, 0xD0, 0xAA, 0xA8]);
        }
        setup.AddRange([0x4C, (byte)entry, (byte)(entry >> 8)]);
        return setup.ToArray();
    }
}
