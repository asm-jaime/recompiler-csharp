namespace NesRecompiler;

internal sealed partial class KeyboardLaunch
{
    public bool HasSelection { get; private set; }

    private byte[][] KeyPoll()
    {
        for (var offset = 0; offset + 13 <= Bank; offset++)
        {
            var code = First[offset..];
            if (code is [0xA9, _, 0x85, _, 0x4C, _, >= 0x80, ..] && Selected(code, offset))
            {
                HasSelection = true;
                return [];
            }
            if (code is [0xA9, >= 65 and <= 90, 0x85, var saved, 0xEA, 0xA5, var loaded, 0xC9, 27, 0xF0, 242,
                    0xC9, 97, ..] && saved == loaded)
            {
                HasSelection = true;
                return [];
            }
            if (code is [0x20, _, >= 0x80, 0x90, >= 2 and < 128 and var distance, ..] && 5 + distance < code.Length)
            {
                var keys = BoundedKeys(offset, offset + 5 + distance);
                if (keys.Length > 0)
                {
                    return keys;
                }
                var arrows = Arrows(offset, code);
                if (arrows.Length > 0)
                {
                    return arrows;
                }
            }
            if (code is [0x20, _, >= 0x80, 0xB0, 248, 0xA5, var key, 0xC9, 27, 0xF0, 242,
                0xC9, 97, 0x90, 3, 0x38, 0xE9, 32, 0x85, _, ..])
            {
                var count = LetterBranches(code[20..]);
                if (count > 0)
                {
                    return Automatic(offset, count, 65, [0x85, key, 0xEA]);
                }
            }
            if (code is [0xA9, 255, 0x85, _, 0x20, _, >= 0x80, 0xB0, 247, ..])
            {
                var grid = LetterGrid(offset, code);
                if (grid.Length > 0)
                {
                    return grid;
                }
            }
            if (code is [0xA5, _, 0xC9, 97, 0x90, 4, ..])
            {
                var letters = Alphabet(offset, code);
                if (letters.Length > 0)
                {
                    return letters;
                }
            }
            if (code is [0xA5, _, 0xF0, 3, 0x4C, _, >= 0x80, 0x4C, _, >= 0x80, 0x20, _, >= 0x80, ..])
            {
                var sprites = SpriteMenu(offset, code);
                if (sprites.Length > 0)
                {
                    return sprites;
                }
            }
        }
        return [];
    }

    private bool Selected(ReadOnlySpan<byte> code, int offset)
    {
        var target = Word(code[5..]) - 0x8000;
        var entry = First[target..];
        var cursor = code[3];
        if (entry is [0xC9, 48 or 65, 0x90, _, 0xF0, _, 0xC9, _, 0xB0, _, ..] &&
            target - offset is >= 15 and <= 140 && First.Slice(target - 8, 8) is
                [0xA5, var key, 0xC9, 96, 0x90, 2, 0xE9, 32] && key == cursor)
        {
            return true;
        }
        if (entry is [0xA5, var variable, ..] && variable == cursor && entry[2..] is
            [0xC9, 27, 0xF0, 239, 0xC9, 13, 0xF0, _, 0xC9, 65, ..] or
            [0xC9, 97, 0x90, 4, 0xC9, _, 0x90, 3, 0x4C, ..] or
            [0xC9, 1, 0xD0, 3, 0x4C, _, >= 0x80, 0xC9, 2, 0xD0, 3, ..])
        {
            return true;
        }
        return target == offset + 10 && entry is [0x20, _, >= 0x80, ..] &&
            First[(Word(entry[1..]) - 0x8000)..] is [0xA9, 0, 0x8D, 0x15, 0x40, 0xA0, 0, 0xA9, 0, 0x99, 0, 0x40, ..];
    }

    private byte[][] BoundedKeys(int poll, int start)
    {
        var code = First[start..];
        if (code is not [0xA5, var key, 0xC9, 96, 0x90, 2, 0xE9, 32, 0xC9, (48 or 65) and var first,
                0x90, _, 0xF0, _, 0xC9, var end, 0xB0, _, 0xC9, _, 0xF0, _, 0xC9, _, 0xF0, _,
                0xC9, _, 0xF0, _, 0xC9, _, 0xD0, 6, 0x4C, _, >= 0x80, 0x4C, _, >= 0x80,
                0x8D, 0xFE, 0x67 or 0x7F, 0xA9, 0x55, 0x8D, 0xFA, _, ..] ||
            code[42] != code[47] || end - first < 4 || first == 48 && end > 58 || end > 91)
        {
            return [];
        }
        var used = new HashSet<byte>();
        for (var offset = 19; offset < 34; offset += 4)
        {
            if (code[offset] < first || code[offset] >= end || !used.Add(code[offset]))
            {
                return [];
            }
        }
        return Dispatch(poll, end - first, first, key, start + 8);
    }

    private int LetterBranches(ReadOnlySpan<byte> code)
    {
        var count = 0;
        while (code is [0xC9, var letter, 0xF0, > 0 and < 128, ..])
        {
            if (letter != count + 65 || count >= 26)
            {
                return 0;
            }
            code = code[4..];
            count++;
        }
        if (count < 4 || code is not [0xD0, >= 128, ..])
        {
            return 0;
        }
        return count;
    }

    private byte[][] LetterGrid(int offset, ReadOnlySpan<byte> code)
    {
        if (code is not [0xA9, 255, 0x85, var key, 0x20, _, >= 0x80, 0xB0, 247, 0xA4, _, 0xA5, _,
                0xC9, 27, 0xF0, 239, 0xC9, 13, 0xF0, _, 0xC9, 65, 0x90, _, 0xC9, 97, 0x90, 3, 0x38, 0xE9, 32,
                0xC9, 65, 0x90, _, 0xC9, >= 67 and <= 91 and var end, 0xB0, _, 0x38, 0xE9, 65,
                0xA8, 0xB9, _, >= 0x80, 0xA8, 0x4C, _, >= 0x80, ..] || key != code[12])
        {
            return [];
        }
        var count = end - 65;
        var table = Word(code[45..]) - 0x8000;
        var entry = Word(code[49..]) - 0x8000;
        if (table + count > Bank || First[entry..] is not [0x84, var store, 0xA5, var load,
            0xC9, 0, 0xF0, _, 0xC9, 1, 0xF0, _, ..] || store != load)
        {
            return [];
        }
        var indices = new HashSet<byte>();
        foreach (var value in First.Slice(table, count))
        {
            if (value >= count || !indices.Add(value))
            {
                return [];
            }
        }
        return Dispatch(offset, count, 65, key, offset + 11);
    }

    private byte[][] Dispatch(int poll, int count, int first, byte key, int destination)
    {
        var address = 0x8000 + destination;
        return Automatic(poll, count, first, [0x85, key, 0x4C, (byte)address, (byte)(address >> 8)]);
    }

    private byte[][] Automatic(int poll, int count, int first, ReadOnlySpan<byte> tail)
    {
        var games = Games(poll, count, first, tail);
        var reset = Word(First[^4..]) - 0x8000;
        if (reset >= 0 && First[reset..] is [0xA9, var flag, 0x8D, var low, 0x7F, 0x4C, _, >= 0x80,
                0x8D, 0x17, 0x40, 0xAD, var load, 0x7F, 0xC9, var check, 0xD0, 3, 0x4C, _, >= 0x80,
                0x4C, _, >= 0x80, ..] && flag == check && low == load && Word(First[(reset + 22)..]) < 0x8000 + poll)
        {
            return SkipPrompt(games, reset + 18, First.Slice(reset + 21, 3));
        }
        for (var offset = 0; offset + 12 <= poll; offset++)
        {
            var code = First[offset..poll];
            if (code is [0xAD, 0xFF, 0x7F, 0xC9, 90, 0xF0, 35, 0xA2, 0, 0x8A, 0x95, 0, 0xE8, 0xD0, 251, ..] &&
                code.Length >= 45 && code[42] == 0x4C && Resume(Word(code[43..]), poll))
            {
                return SkipPrompt(games, offset, [0xA9, 90, 0xEA]);
            }
            if (code is [0xAD, _, 7, 0xC9, 64, 0xD0, 3, 0x4C, _, _, 0xA2, 0, 0x8A, 0x95, 0, 0xE8, 0xD0, 251, ..]
                && Resume(Word(code[8..]), poll))
            {
                return SkipPrompt(games, offset + 5, [0xEA, 0xEA]);
            }
            if (code is [0xA5, _, 0xC9, 13, 0xD0, 3, 0x4C, _, >= 0x80, 0x4C, _, >= 0x80, ..])
            {
                var start = Word(code[7..]) - 0x8000;
                if (start > offset && start < poll && Word(code[10..]) < 0x8000 + offset && SpriteStart(start))
                {
                    return SkipPrompt(games, offset + 4, [0xEA, 0xEA]);
                }
            }
        }
        return SkipStudyPrompt(games, 0, poll);
    }

    private byte[][] SkipStudyPrompt(byte[][] games, int start, int poll)
    {
        var menu = Program.Slice(start, poll);
        for (var offset = 0; offset + 23 <= menu.Length; offset++)
        {
            var code = menu[offset..];
            if (code is [0xA9, 90, 0x8D, 0xFD, 0x67 or 0x7F, 0xAD, 0xFF, _, 0xC9, 90, 0xF0, 11 or 26, 0x20, ..] &&
                code[4] == code[7] && code.Length >= 12 + code[11])
            {
                return SkipPrompt(games, start + offset + 5, [0xA9, 90, 0xEA]);
            }
        }
        return games;
    }

    private bool SpriteStart(int start)
    {
        var code = First[start..];
        if (code is [0x20, _, >= 0x80, ..])
        {
            var address = Word(code[1..]);
            var delay = First[(address - 0x8000)..];
            if (delay is not [0xAD, 2, 0x20, 0x10, 251, 0xE6, var counter, 0xA5, var load, 0xC9, > 0,
                0xD0, 1, 0x60, 0x4C, _, _, ..] || counter != load || Word(delay[15..]) != address)
            {
                return false;
            }
            code = code[3..];
        }
        return code is [0x78, 0xD8, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, ..];
    }

    private bool Resume(int address, int poll)
    {
        var offset = address - 0x8000;
        return offset >= 0 && offset < poll &&
            First[offset..] is [0xA2, 255, 0x9A, 0xA2, 0, 0x8A, 0x95, 0, 0xE8, 0xD0, 251, ..];
    }

    private byte[][] SkipPrompt(byte[][] games, int offset, ReadOnlySpan<byte> code)
    {
        foreach (var game in games)
        {
            code.CopyTo(game.AsSpan(16 + offset));
        }
        return games;
    }
}
