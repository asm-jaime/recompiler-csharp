using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class PagedHandlerDirectory(int pageSize)
{
    public sealed record Selection(int Address, byte Setting, byte Argument);

    private int Offset(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes) & (pageSize - 1);

    public Selection[] Read(ReadOnlySpan<byte> menu, bool bounded)
    {
        for (var offset = 0; offset + 66 <= menu.Length; offset++)
        {
            var code = menu.Slice(offset, 66);
            if (code is not [0xA5, _, 0xC9, >= 2, 0x90, 5, 0x38, 0xE9, _, 0xD0, _, 0x0A, 0xAA,
                0xBD, _, _, 0x85, 0, 0xBD, _, _, 0x85, 1, 0xA5, _, 0x0A, 0x0A, 0xA8, 0xB1, 0,
                0x8D, 0xF2, 4, 0xC8, 0xB1, 0, 0x8D, 0xF0, 4, 0xC8, 0xB1, 0, 0x8D, 0xF1, 4, 0xC8, 0xB1, 0,
                0x8D, 0xF3, 4, 0xAD, _, _, 0x85, 2, 0xAD, _, _, 0x85, 3, 0xAD, 0xF0, 4, 0x0A, 0xA8] ||
                code[3] != code[8])
            {
                continue;
            }
            var table = Offset(code[14..]);
            var pageCount = code[3];
            var pointer = Offset(code[52..]);
            if (table + 2 * pageCount > menu.Length || pointer + 2 > menu.Length)
            {
                throw new InvalidDataException("Invalid game directory.");
            }
            var handlers = Offset(menu[pointer..]);
            var width = (Offset(menu[(table + 2)..]) - Offset(menu[table..])) / 4;
            if (width is < 1 or > 64)
            {
                throw new InvalidDataException("Invalid game page size.");
            }
            var limit = menu.Length;
            if (bounded)
            {
                if (handlers != pointer + 2)
                {
                    return [];
                }
                limit = TableEnd(menu, handlers);
                if (limit < 0)
                {
                    return [];
                }
            }
            var selections = new List<Selection>();
            for (var page = 0; page < pageCount; page++)
            {
                var first = Offset(menu[(table + page * 2)..]);
                if (first + width * 4 > menu.Length)
                {
                    throw new InvalidDataException("Truncated game page.");
                }
                for (var slot = 0; slot < width; slot++)
                {
                    var choice = menu.Slice(first + slot * 4, 4);
                    var address = handlers + 2 * choice[1];
                    if (bounded && address + 2 > limit)
                    {
                        continue;
                    }
                    if (address + 2 > menu.Length)
                    {
                        throw new InvalidDataException("Invalid game handler.");
                    }
                    selections.Add(new Selection(Offset(menu[address..]), choice[2], choice[3]));
                }
            }
            return selections.ToArray();
        }
        return [];
    }

    private int TableEnd(ReadOnlySpan<byte> menu, int start)
    {
        var end = menu.Length;
        var position = start;
        while (position + 2 <= end && position < start + 256)
        {
            var pointer = BinaryPrimitives.ReadUInt16LittleEndian(menu[position..]);
            if (pointer < 65536 - pageSize || Offset(menu[position..]) <= position)
            {
                return -1;
            }
            end = Math.Min(end, Offset(menu[position..]));
            position += 2;
        }
        if (position != end || position - start < 4)
        {
            return -1;
        }
        return end;
    }
}
