using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class MaxiSplit
{
    private const int PageSize = 32768;

    public byte[][] Extract(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters)
    {
        if (program.Length != characters.Length || program.Length > 16 * PageSize || program.Length % PageSize != 0)
        {
            throw new InvalidDataException("Expected matching program and character blocks on mapper 234.");
        }
        var first = program[..PageSize];
        ReadOnlySpan<byte> launch = [0xBD, 0x80, 0xFF, 0x6C, 0xFC, 0xFF];
        var dispatch = first.IndexOf(launch);
        if (dispatch < 0)
        {
            throw new InvalidDataException("Missing mapper 234 bank selection.");
        }
        var menu = Entries(first, dispatch);
        var games = new List<byte[]>();
        var used = new HashSet<int>();
        foreach (var (index, entry) in menu)
        {
            var selector = first[0x7F80 + index];
            var page = selector & 15;
            var size = PageSize;
            if ((selector & 0x40) != 0)
            {
                page &= 14;
                size *= 2;
            }
            if (page == 0 && entry is null || (selector & 0x30) != 0 || page * PageSize + size > program.Length ||
                !used.Add(page) || size == PageSize * 2 && !used.Add(page + 1))
            {
                throw new InvalidDataException("Invalid or overlapping mapper 234 selection.");
            }
            var start = page * PageSize;
            games.Add(new GameImage().Create(234, (selector & 0x80) == 0,
                program.Slice(start, size), characters.Slice(start, size), entry));
        }
        if (games.Count < 2 || used.Count + 1 < program.Length / PageSize)
        {
            throw new InvalidDataException("Incomplete mapper 234 selection table.");
        }
        return games.ToArray();
    }

    private List<(int Index, int? Entry)> Entries(ReadOnlySpan<byte> first, int dispatch)
    {
        var menu = new List<(int, int?)>();
        var limit = Math.Min(dispatch + 96, first.Length - 22);
        for (var offset = dispatch + 6; offset < limit; offset++)
        {
            if (first[offset..] is not [0xBD, _, _, 0x85, var high, 0xBD, _, _, 0x85, var low,
                0xA0, 0, 0xB1, var pointer, 0xAA, 0xCA, 0xF0, _, 0xCA, 0xF0, 1, 0x60, ..] ||
                pointer != low || high != low + 1)
            {
                continue;
            }
            var table = BinaryPrimitives.ReadUInt16LittleEndian(first[(offset + 1)..]);
            if (table < 0x8000 || table + 1 != BinaryPrimitives.ReadUInt16LittleEndian(first[(offset + 6)..]))
            {
                continue;
            }
            for (var record = table - 0x8000; record + 2 <= first.Length && menu.Count < 32; record += 2)
            {
                var item = BinaryPrimitives.ReadUInt16BigEndian(first[record..]) - 0x8000;
                if (item < 0 || item + 6 > first.Length || first[item] == 0)
                {
                    break;
                }
                if (first[item] == 2)
                {
                    menu.Add((0, SharedEntry(first, offset + 22)));
                }
                else if (first[item] == 1 && first[item + 4] is > 0 and < 32)
                {
                    menu.Add((first[item + 4], null));
                }
                else
                {
                    throw new InvalidDataException("Invalid mapper 234 menu entry.");
                }
            }
            return menu;
        }
        for (var index = 1; index < 32 && first[0x7F80 + index] != 0; index++)
        {
            menu.Add((index, null));
        }
        return menu;
    }

    private int SharedEntry(ReadOnlySpan<byte> program, int entry)
    {
        if (program[entry..] is [0x20, var low, var high, ..] && high >= 0x80)
        {
            var target = ((high & 0x7F) << 8) | low;
            if (program[target..] is [0xA5, var counter, 0xC5, var same, 0xF0, 0xFC, 0x60, ..] && counter == same)
            {
                entry += 3;
            }
        }
        return 0x8000 + entry;
    }
}
