namespace NesRecompiler;

internal sealed partial class KeyboardLaunch
{
    private byte[][] Arrows(int offset, ReadOnlySpan<byte> code)
    {
        if (code is not [0x20, _, >= 0x80, 0x90, 18, 0x4C, _, _, 0x4C, _, >= 0x80, ..] ||
            Word(code[6..]) != 0x8000 + offset || code.Length < 60 ||
            code[23..] is not [0xA5, _, 0xC9, 5, 0xD0, 3, 0x4C, _, >= 0x80,
                0xC9, 24, 0xD0, 3, 0x4C, _, >= 0x80, 0xC9, 4, 0xD0, 3, 0x4C, _, >= 0x80,
                0xC9, 19, 0xD0, 3, 0x4C, _, >= 0x80, 0xC9, 13, 0xF0, 207, 0x4C, _, _, ..] ||
            Word(code[58..]) != 0x8000 + offset)
        {
            return [];
        }
        var destination = Word(code[9..]) - 0x8000;
        var up = Word(code[30..]) - 0x8000;
        var down = Word(code[37..]) - 0x8000;
        if (First[up..] is not [0xA5, var cursor, 0xC9, 1, 0xD0, 20, 0xA9, >= 4 and <= 64 and var count,
                0x85, var saved, ..] || cursor != saved ||
            !First[down..].StartsWith((ReadOnlySpan<byte>)[0xA5, cursor, 0xC9, count, 0xD0, 20, 0xA9, 1, 0x85, cursor]))
        {
            return [];
        }
        var dispatch = First[destination..];
        if (dispatch is not [0xA5, var selected, 0xC9, 1, 0xD0, 3, 0x4C, _, >= 0x80, 0xC9, 2, 0xD0, 3, ..] ||
            selected != cursor)
        {
            return [];
        }
        var cases = new HashSet<byte>();
        dispatch = dispatch[2..];
        while (dispatch is [0xC9, > 0 and var value, 0xD0, 3, 0x4C, _, >= 0x80, ..])
        {
            if (value > count || !cases.Add(value))
            {
                return [];
            }
            dispatch = dispatch[7..];
        }
        if (!cases.Contains(count) || dispatch is not [0xC9, > 0 and var last, 0xF0, 249, 0x4C, _, >= 0x80, ..] ||
            last > count || !cases.Add(last))
        {
            return [];
        }
        return Dispatch(offset, count, 1, cursor, destination);
    }

    private byte[][] Alphabet(int offset, ReadOnlySpan<byte> code)
    {
        if (code is not [0xA5, var key, 0xC9, 97, 0x90, 4, 0xC9, >= 99 and <= 123 and var end, 0x90, 3,
                0x4C, _, >= 0x80, 0x38, 0xE9, 97, 0x85, var index, 0x4C, _, >= 0x80, 0xA5, var cursor, 0xD0, 3,
                0x4C, _, _, 0xA5, _, 0xC9, var limit, 0x90, 3, 0x4C, _, _, 0xA5, _, 0x38, 0xE9, 1, 0x85, _, ..] ||
            code[29] != cursor || code[38] != cursor || index != code[43] || limit != end - 96 ||
            Word(code[11..]) != Word(code[26..]) || Word(code[11..]) != Word(code[35..]))
        {
            return [];
        }
        var poll = Word(code[11..]) - 0x8000;
        var dispatch = First[(Word(code[19..]) - 0x8000)..];
        if (poll + 18 > offset || First[poll..] is not [0x20, _, >= 0x80, 0x20, _, >= 0x80, 0xD0, 10,
                0xA5, _, 0xD0, 9, 0xA5, _, 0xD0, _, 0xF0, 238, ..] ||
            dispatch is not [0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0x8D, 0x15, 0x40, 0xA5, _, 0xF0, 3,
                0x4C, _, >= 0x80, 0xA5, var selection, 0x0A, 0xA8, 0xB9, _, >= 0x80, 0x85, var low,
                0xB9, _, _, 0x85, var high, 0x6C, var pointer, 0, ..] || selection != index ||
            low != pointer || high != low + 1 || Word(dispatch[23..]) + 1 != Word(dispatch[28..]))
        {
            return [];
        }
        var table = Word(dispatch[23..]) - 0x8000;
        var count = end - 97;
        if (table + 2 * count > Bank)
        {
            return [];
        }
        var entries = new HashSet<int>();
        for (var position = 0; position < count; position++)
        {
            var entry = Word(First[(table + position * 2)..]);
            if (entry is < 0x8000 or >= 0xFFFA)
            {
                return [];
            }
            entries.Add(entry);
        }
        if (entries.Count < 2)
        {
            return [];
        }
        return Dispatch(poll, count, 97, key, offset);
    }

    private byte[][] SpriteMenu(int poll, ReadOnlySpan<byte> code)
    {
        var dispatch = First[(Word(code[11..]) - 0x8000)..];
        if (Word(code[5..]) != 0x8000 + poll + 10 || dispatch is not
            [0xA9, 0, 0x8D, 0x15, 0x40, 0xA0, 0, 0xA9, 0, 0x99, 0, 0x40, 0xC8, 0xC0, 20,
                0xD0, 246, 0xA5, var cursor, ..])
        {
            return [];
        }
        var choices = new HashSet<byte>();
        var service = -1;
        dispatch = dispatch[19..];
        while (dispatch is [0xC9, > 0 and var choice, 0xD0, 5, 0xA9, _, 0x20, _, >= 0x80, ..])
        {
            if (service >= 0 && Word(dispatch[7..]) != service || !choices.Add(choice))
            {
                return [];
            }
            service = Word(dispatch[7..]);
            dispatch = dispatch[9..];
        }
        var target = -1;
        var direct = 0;
        while (dispatch is [0xC9, > 0 and var choice, 0xD0, 18, 0xA9, _, 0x8D, 4, 6, 0xA9, _, 0x8D, 2, 6,
                   0xA9, >= 0x80, 0x8D, 3, 6, 0x4C, _, >= 0x80, ..])
        {
            if (target >= 0 && Word(dispatch[20..]) != target || !choices.Add(choice))
            {
                return [];
            }
            target = Word(dispatch[20..]);
            direct++;
            dispatch = dispatch[22..];
        }
        var count = choices.Count + 1;
        if (service < 0 || direct != 2 || count is < 5 or > 32 || choices.Max() != count || !Positions(cursor, count))
        {
            return [];
        }
        return Dispatch(poll, count, 1, cursor, poll + 10);
    }

    private bool Positions(byte cursor, int count)
    {
        for (var offset = 0; offset + (count - 1) * 21 + 15 <= Bank; offset++)
        {
            var row = First[offset..];
            var index = 1;
            while (index < count && row is [0xC9, var number, 0xD0, 17, 0xA9, _, 0x8D, 0, 2,
                0xA9, _, 0x8D, 3, 2, 0xA9, var value, 0x85, var destination, 0x4C, _, >= 0x80, ..] &&
                number == index && value == index && destination == cursor)
            {
                row = row[21..];
                index++;
            }
            if (index == count && row is [0xA9, _, 0x8D, 0, 2, 0xA9, _, 0x8D, 3, 2,
                0xA9, var last, 0x85, var save, 0x60, ..] && last == count && save == cursor)
            {
                return true;
            }
        }
        return false;
    }
}
