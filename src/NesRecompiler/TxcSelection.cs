using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class TxcSelection
{
    public byte[][] Extract(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, bool vertical)
    {
        var handler = Word(program[^6..]) - 0x8000;
        if (handler < 0 || program[handler..] is not [0x48, 0xAD, var cursor, var page, ..])
        {
            return [];
        }
        var interrupts = new List<int>();
        var code = program[(handler + 1)..];
        while (code is [0xAD, var address, var high, 0xC9, var slot, 0xD0, 4, 0x68, 0x4C, _, >= 0x80, ..] &&
            address == cursor && high == page && slot == interrupts.Count + 1)
        {
            interrupts.Add(Word(code[9..]));
            code = code[11..];
        }
        if (interrupts.Count is < 2 or > 12 || code is not [0x68, 0x40, ..])
        {
            return [];
        }

        for (var offset = 0; offset + 8 + interrupts.Count * 10 <= program.Length; offset++)
        {
            var menu = program[offset..];
            if (menu is [0xAD, _, _, 0xC9, 3, 0xD0, var skip, ..] && skip == interrupts.Count * 10 && menu[7 + skip] == 0x60)
            {
                var entries = Entries(menu[7..], cursor, page, interrupts.Count);
                if (entries.Count == interrupts.Count && entries[0] > 0x8000 + offset + skip + 7)
                {
                    return Games(program, characters, vertical, entries, interrupts);
                }
            }
        }
        return [];
    }

    private List<int> Entries(ReadOnlySpan<byte> code, byte cursor, byte page, int count)
    {
        var entries = new List<int>();
        while (entries.Count < count &&
            code is [0xAD, var address, var high, 0xC9, var slot, 0xD0, 3, 0x4C, _, >= 0x80, ..] &&
            address == cursor && high == page && slot == entries.Count + 1)
        {
            entries.Add(Word(code[8..]));
            code = code[10..];
        }
        return entries;
    }

    private byte[][] Games(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, bool vertical,
        List<int> entries, List<int> interrupts)
    {
        ReadOnlySpan<byte> start = [0x78, 0xD8, 0xA2, 0, 0x8E, 0, 0x20, 0x8E, 1, 0x20, 0xCA, 0x9A,
            0xAD, 2, 0x20, 0x30, 0xFB, 0xAD, 2, 0x20, 0x10, 0xFB];
        var games = new List<byte[]>();
        entries.Add(0xFFFA);
        for (var index = 0; index < interrupts.Count; index++)
        {
            var entry = entries[index];
            var end = entries[index + 1];
            var interrupt = interrupts[index];
            var offset = entry - 0x8000;
            if (interrupt < entry + start.Length || interrupt >= end || !program[offset..].StartsWith(start))
            {
                return [];
            }
            var selected = new byte[program.Length];
            program[..(entries[0] - 0x8000)].CopyTo(selected);
            program.Slice(offset, end - entry).CopyTo(selected.AsSpan(offset));
            if (characters.Length < 32768 &&
                !AvailableBanks(selected.AsSpan(offset, end - entry), entry, characters.Length / 8192))
            {
                continue;
            }
            BinaryPrimitives.WriteUInt16LittleEndian(selected.AsSpan(^6), (ushort)interrupt);
            BinaryPrimitives.WriteUInt16LittleEndian(selected.AsSpan(^2), (ushort)entry);
            games.Add(new GameImage().Create(36, vertical, selected, characters, entry));
        }
        return games.ToArray();
    }

    private bool AvailableBanks(Span<byte> program, int entry, int count)
    {
        var table = -1;
        byte cursor = 0;
        for (var offset = 0; offset + 23 <= program.Length; offset++)
        {
            var code = program[offset..];
            if (code is [0xA6, var index, 0xBD, _, _, 0x9D, _, _, 0x8D, 0, 0x42, 0x8D, 0x20, 0x41, 0x60,
                    128, 129, 130, 131, 132, 133, 134, 135, ..] &&
                Word(code[3..]) == entry + offset + 15 && Word(code[6..]) == Word(code[3..]))
            {
                if (table >= 0)
                {
                    return false;
                }
                cursor = index;
                table = offset + 15;
            }
        }
        if (table < 0)
        {
            return false;
        }
        var used = false;
        for (var offset = 0; offset + 2 <= program.Length; offset++)
        {
            if (program[offset + 1] != cursor)
            {
                continue;
            }
            if (program[offset] == 0x85)
            {
                if (offset < 2 || program[offset - 2] != 0xA9 || program[offset - 1] >= count)
                {
                    return false;
                }
                used = true;
            }
            if (program[offset] is 0x84 or 0x86 or 0x94 or 0x95 or 0x96 or 0xE6 or 0xC6 or 0x06 or 0x26 or 0x46 or 0x66)
            {
                return false;
            }
        }
        for (var index = 0; index < count; index++)
        {
            program[table + index] = (byte)index;
        }
        return used;
    }

    public byte[][] Sachen(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, bool vertical, int mapper)
    {
        var first = program[..32768];
        var second = program[32768..];
        var reset = Word(first[^4..]);
        if (reset is < 0x8000 or >= 0xFFFA || reset != Word(second[^4..]) || first.SequenceEqual(second))
        {
            return [];
        }
        var offset = reset - 0x8000;
        var code = first[offset..];
        if (code is [0x78, 0xD8, 0xA2, 0xFF, 0x9A, ..] && second[offset..].StartsWith(code[..5]))
        {
            return SharedChoices(mapper, program, characters, vertical);
        }
        if (mapper != 150 || code is not [0xA9, 5, 0x8D, 0, 0x41, 0xA9, 0 or 1, 0x8D, 1, 0x41, ..] ||
            !code[10..].StartsWith(code[..10]) || !second[offset..].StartsWith(code[..20]))
        {
            return [];
        }
        var image = new GameImage();
        return [image.Create(150, vertical, first, characters), image.Create(150, vertical, second, characters)];
    }

    private byte[][] SharedChoices(int mapper, ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, bool vertical)
    {
        var menu = program[..32768];
        for (var offset = 0; offset + 32 <= menu.Length; offset++)
        {
            var select = menu[offset..];
            if (select is not [0xA5, var pad, 0x29, 0x20, 0xF0, >= 15 and < 128 and var distance, ..] ||
                select.Length < distance + 37)
            {
                continue;
            }
            var start = select[(6 + distance)..];
            if (start is not [0xA5, _, 0x29, 0x10, 0xF0, 0xF9, 0xA5, var flag, 0xF0, 0xF5, 0xAE, var low,
                    < 8 and var high, 0xBD, _, >= 0x80, 0x85, var state, 0xE6, var update, 0xA9, 0, 0x85, 0,
                    0x85, _, 0x85, _, 0x85, _, 0x60, ..] || start[1] != pad || state + 1 != update || start[29] != flag)
            {
                continue;
            }
            var body = select.Slice(6, distance);
            var wrap = body.IndexOf((ReadOnlySpan<byte>)[0xEE, low, high, 0xAD, low, high, 0xC9]);
            if (wrap < 0 || body[wrap..] is not [_, _, _, _, _, _, _, >= 2 and <= 32 and var count,
                    0x90, 5, 0xA9, 0, 0x8D, _, _, ..] || body[wrap + 13] != low || body[wrap + 14] != high)
            {
                continue;
            }
            var table = Word(start[14..]) - 0x8000;
            if (table + count > menu.Length || menu.Slice(table, count).ToArray().Distinct().Count() != count)
            {
                return [];
            }
            var games = new byte[count][];
            var entry = 0x8000 + offset + 16 + distance;
            for (byte choice = 0; choice < count; choice++)
            {
                var game = new GameImage().Create(mapper, vertical, program, characters);
                byte[] launch = [0xA9, choice, 0x8D, low, high, 0x4C, (byte)entry, (byte)(entry >> 8)];
                launch.CopyTo(game, 16 + offset);
                games[choice] = game;
            }
            return games;
        }
        return [];
    }

    private int Word(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code);
}
