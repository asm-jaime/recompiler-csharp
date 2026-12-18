using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class HesMenu
{
    private const int ProgramSize = 32768;
    private const int PageSize = 8192;
    private sealed record Selection(byte Register, int Entry, int Page, int Bank);

    public byte[][] Extract(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters)
    {
        if (program.Length % ProgramSize != 0 || characters.Length % PageSize != 0)
        {
            return [];
        }
        for (var offset = 0; offset < program.Length; offset += ProgramSize)
        {
            var menu = program.Slice(offset, ProgramSize);
            var choices = ReadTables(menu, program);
            if (choices.Length > 0)
            {
                return Export(program, characters, choices);
            }
        }
        return [];
    }

    private Selection[] ReadTables(ReadOnlySpan<byte> menu, ReadOnlySpan<byte> program)
    {
        for (var offset = 0; offset + 12 <= menu.Length; offset++)
        {
            var code = menu[offset..];
            if (code is [0xA5, var cursor, 0xAA, 0xBD, _, >= 0x80, 0x8D, _, < 8, 0xBD, _, >= 0x80,
                0x8D, _, < 8, 0xBD, _, >= 0x80, 0x8D, 0x20, 0x41, 0x4C, _, _, ..] &&
                Word(code[7..]) + 1 == Word(code[13..]))
            {
                var count = Limit(code, cursor);
                var banks = Word(code[16..]) - 0x8000;
                var low = Word(code[4..]) - 0x8000;
                var high = Word(code[10..]) - 0x8000;
                if (low == banks + count && high == low + count)
                {
                    return Columns(menu, count, banks, low, high);
                }
            }
            if (code is [0xA5, var index, 0xAA, 0xBD, _, >= 0x80, 0x8D, 0x20, 0x41, 0x6C, _, >= 0x80, ..])
            {
                var count = Limit(code, index);
                var banks = Word(code[4..]) - 0x8000;
                var vector = Word(code[10..]) - 0x8000;
                if (count < 2 || banks + count > menu.Length || vector > ProgramSize - 2)
                {
                    continue;
                }
                var slots = new Selection[count];
                for (var slot = 0; slot < count; slot++)
                {
                    var choice = Decode(menu[banks + slot], 0);
                    var pointer = choice.Bank * ProgramSize % program.Length + vector;
                    if (pointer + 2 > program.Length)
                    {
                        return [];
                    }
                    slots[slot] = choice with { Entry = Word(program[pointer..]) };
                }
                return slots;
            }
            if (code is [0xA4, var position, 0xBE, _, >= 0x80, 0xB9, _, >= 0x80, 0xB9, _, >= 0x80, 0x8D, _, < 8,
                0xB9, _, >= 0x80, 0x8D, _, < 8, 0xEA, 0xB9, _, _, 0x8D, 0x20, 0x41, 0x4C, _, _, ..] &&
                Word(code[6..]) == Word(code[22..]) && Word(code[12..]) + 1 == Word(code[18..]))
            {
                var count = Word(code[6..]) - Word(code[3..]);
                if (count is < 2 or > 8)
                {
                    continue;
                }
                byte[] limit = [0xA5, position, 0xC9, (byte)(count - 1), 0x10, 0xF5, 0xE6, position];
                if (code.IndexOf(limit) >= 0)
                {
                    return Columns(menu, count, Word(code[6..]) - 0x8000,
                        Word(code[9..]) - 0x8000, Word(code[15..]) - 0x8000);
                }
            }
        }
        return [];
    }

    private int Limit(ReadOnlySpan<byte> code, byte cursor)
    {
        var window = code[..Math.Min(1024, code.Length)];
        for (var offset = 0; offset + 10 <= window.Length; offset++)
        {
            if (window[offset..] is [0xA9, >= 2 and <= 8 and var count, 0x85, var limit,
                0x20, _, >= 0x80, 0x4C, 0, 4, ..])
            {
                byte[] next = [0xE6, cursor, 0xA5, cursor, 0xC5, limit, 0x90, 4, 0xA9, 0, 0x85, cursor];
                if (window[offset..].IndexOf(next) >= 0)
                {
                    return count;
                }
            }
        }
        return 0;
    }

    private Selection[] Columns(ReadOnlySpan<byte> menu, int count, int banks, int low, int high)
    {
        if (count < 2 || Math.Max(banks, Math.Max(low, high)) + count > menu.Length)
        {
            return [];
        }
        var selections = new Selection[count];
        for (var slot = 0; slot < count; slot++)
        {
            selections[slot] = Decode(menu[banks + slot], menu[low + slot] | (menu[high + slot] << 8));
        }
        return selections;
    }

    private Selection Decode(byte value, int entry) =>
        new(value, entry, (value & 7) | ((value >> 3) & 8), (value >> 3) & 7);

    private byte[][] Export(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, Selection[] choices)
    {
        var games = new List<byte[]>();
        var banks = new HashSet<int>();
        foreach (var choice in choices)
        {
            var bank = choice.Bank % (program.Length / ProgramSize);
            if (choice.Entry is < 0x8000 or >= 0xFFFA || !banks.Add(bank))
            {
                return [];
            }
            var width = 4;
            while (width > 1 && (width * PageSize > characters.Length ||
                choices.Any(other => other != choice && other.Page / width == choice.Page / width)))
            {
                width /= 2;
            }
            if (choices.Count(other => other.Page / 4 == choice.Page / 4) > 2)
            {
                width = 1;
            }
            var first = choice.Page / width * width;
            if ((first + width) * PageSize > characters.Length)
            {
                return [];
            }
            var image = new GameImage().Create(113, (choice.Register & 128) != 0,
                program.Slice(bank * ProgramSize, ProgramSize),
                characters.Slice(first * PageSize, width * PageSize), choice.Entry);
            games.Add(new RamLaunch().WithStartup(image,
                [0xA9, choice.Register, 0x8D, 0x20, 0x41, 0x4C, (byte)choice.Entry, (byte)(choice.Entry >> 8)]));
        }
        return games.ToArray();
    }

    private int Word(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code);
}
