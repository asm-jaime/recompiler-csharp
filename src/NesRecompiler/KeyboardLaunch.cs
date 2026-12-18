using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class KeyboardLaunch(NromCartridge cartridge)
{
    private const int Bank = 32768;
    private ReadOnlySpan<byte> Program => cartridge.ProgramRom.Span;
    private ReadOnlySpan<byte> First => Program[..Bank];

    public byte[][] Extract()
    {
        var reset = Word(First[^4..]);
        if (reset is < 0x8000 or >= 0xFFFA)
        {
            return [];
        }
        var boot = First[(reset - 0x8000)..];
        if (cartridge.MapperNumber == 178)
        {
            var games = Desktop(0);
            if (games.Length > 0)
            {
                return games;
            }
            return Waixing();
        }
        if (boot is [0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0xA0, 0, 0xB9, _, _, 0x99, 0, < 8 and var page,
                0xC8, 0xC0, >= 8, 0xD0, 0xF5, 0x4C, 0, var target, 0xA9, > 0 and var bank, 0x8D, 0, 0x80,
                0x6C, 0xFC, 0xFF, ..] && page == target && Word(boot[11..]) == reset + 24 && bank < Program.Length / Bank)
        {
            return Desktop(bank);
        }
        return Installed(boot);
    }

    private byte[][] Desktop(int bank)
    {
        var menu = Program.Slice(bank * Bank, Bank);
        var reset = Word(menu[^4..]) - 0x8000;
        if (reset < 0 || menu[reset..] is not [0x78, 0xD8, 0xA2, _, 0x9A, ..])
        {
            return [];
        }
        for (var offset = reset; offset + 29 <= menu.Length; offset++)
        {
            var keys = menu[offset..];
            if (keys is not [0xC9, 65, 0x90, 25, 0xC9, >= 67 and <= 91 and var end, 0xB0, 5, 0x85, var cursor,
                    0x4C, _, >= 0x80, 0xC9, 97, 0x90, 12, 0xC9, var lower, 0xB0, 8, 0x38, 0xE9, 32,
                    0x85, _, 0x4C, _, _, ..] || lower != end + 32 || !keys.Slice(8, 5).SequenceEqual(keys.Slice(24, 5)))
            {
                continue;
            }
            var entry = Word(keys[11..]);
            var dispatch = menu[(entry - 0x8000)..];
            var count = end - 65;
            var fromMemory = dispatch is [0xA5, _, 0xC9, 0, 0xD0, _, ..] && dispatch[1] == cursor;
            var fromAccumulator = dispatch is [0x38, 0xE9, 65, 0x0A, 0xAA, ..] or
                [0xAA, 0xA9, 0, 0x8D, _, 2, 0x20, _, _, 0x8A, 0x38, 0xE9, 65, 0x0A, 0xAA, ..];
            if ((!fromMemory && !fromAccumulator) ||
                !DesktopTable(menu, dispatch[..Math.Min(128, dispatch.Length)], count))
            {
                continue;
            }
            for (var start = reset; start + 7 <= offset; start++)
            {
                if (menu[start..] is [0xAD, _, 1, 0xC9, 0x5A, 0xF0, > 0 and < 128, ..])
                {
                    return Games(bank * Bank + start, count, 65, [0x85, cursor, 0x4C, (byte)entry, (byte)(entry >> 8)]);
                }
            }
        }
        return [];
    }

    private bool DesktopTable(ReadOnlySpan<byte> menu, ReadOnlySpan<byte> code, int count)
    {
        var subtract = code.IndexOf((ReadOnlySpan<byte>)[0x38, 0xE9, 65, 0x0A, 0xAA]);
        if (subtract < 0)
        {
            return false;
        }
        for (var offset = subtract + 5; offset + 14 <= code.Length; offset++)
        {
            var load = code[offset..];
            if (load is [0xBD, _, >= 0x80, 0x85, var low, 0xE8, 0xBD, _, _, 0x85, var high, 0x6C, var pointer, 0, ..]
                && low == pointer && high == low + 1 && Word(load[1..]) == Word(load[7..]))
            {
                return MenuEntries(menu, Word(load[1..]), count);
            }
        }
        return false;
    }

    private bool MenuEntries(ReadOnlySpan<byte> menu, int address, int count)
    {
        if (address < 0x8000 || address + count * 2 > 65536)
        {
            return false;
        }
        var entries = new HashSet<int>();
        for (var index = 0; index < count; index++)
        {
            var entry = Word(menu[(address - 0x8000 + index * 2)..]);
            if (entry is < 0x8000 or >= 0xFFFA || !entries.Add(entry))
            {
                return false;
            }
        }
        return true;
    }

    private byte[][] Installed(ReadOnlySpan<byte> boot)
    {
        if (boot is not [0xD8, 0x78, 0xA2, 16, 0xA0, 0, 0xB9, _, >= 0x80, 0x99, _, 1, 0xC8, 0xCA, 0xD0, 0xF6,
                0xA9, 0, 0x8D, 0, 0x48, 0x8D, 3, 0x48, 0x4C, _, >= 0x80, ..] ||
            First[(Word(boot[7..]) - 0x8000)..] is not [0x8D, 0, 0x80, _, _, _, _, _, _, _, _, _, _, _, _, 0x60, ..])
        {
            return [];
        }
        var start = Word(boot[25..]) - 0x8000;
        if (First[start..] is not [0x78, 0xD8, 0xA9, 0x40, 0x8D, 0x17, 0x40, 0xA9, 0, 0x8D, 0, 0x20,
            0x8D, 1, 0x20, 0xA2, _, 0x9A, 0xAD, _, 1, 0xC9, _, 0xF0, _, 0x20, ..])
        {
            return [];
        }
        for (var position = 0; position + 36 <= Bank; position++)
        {
            var code = First[position..];
            if (code is not [0xAD, var cursor, 1, 0x85, var index, 0x20, _, >= 0x80, 0xA9, 0,
                0x8D, 0x15, 0x40, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0xA5, _, 0x0A, 0xAA, 0xBD, _, >= 0x80,
                0x85, var low, 0xBD, _, _, 0x85, var high, 0x6C, var pointer, 0, ..] ||
                code[20] != index || low != pointer || low + 1 != high || Word(code[29..]) != Word(code[24..]) + 1)
            {
                continue;
            }
            var count = LetterCount(cursor);
            if (count < 2 || !MenuEntries(First, Word(code[24..]), count))
            {
                return [];
            }
            var address = position + 0x8000;
            return Games(start + 18, count, 0, [0x8D, cursor, 1, 0x4C, (byte)address, (byte)(address >> 8)]);
        }
        return [];
    }

    private int LetterCount(byte cursor)
    {
        for (var position = 0; position + 14 <= Bank; position++)
        {
            if (First[position..] is [0xC9, 65, 0x90, _, 0xC9, >= 67 and <= 91 and var end, 0xB0, _,
                    0x38, 0xE9, 65, 0x8D, var destination, 1, ..] && cursor == destination)
            {
                return end - 65;
            }
        }
        return 0;
    }

    private byte[][] Waixing()
    {
        for (var offset = 0; offset + 39 <= Bank; offset++)
        {
            var key = First[offset..];
            if (key is not [0xA5, _, 0xF0, 0xF9, 0xC9, 65, 0x90, 0xF5, 0xC9, >= 67 and <= 91 and var end,
                0xB0, 6, 0x38, 0xE9, 65, 0x4C, _, _, 0xC9, 97, 0x90, 0xE7, 0xC9, var lower, 0xB0, 0xE3,
                0x38, 0xE9, 97, 0x85, var cursor, 0xA9, 0, 0x8D, 1, 0x20, 0x8D, 0, 0x20, ..] ||
                end + 32 != lower || Word(key[16..]) != 0x8000 + offset + 29)
            {
                continue;
            }
            var count = end - 65;
            if (BankTable(offset + 39, cursor, count))
            {
                return Games(offset, count, 65, []);
            }
        }
        return [];
    }

    private bool BankTable(int start, byte cursor, int count)
    {
        for (var offset = start; offset < start + 512 && offset + 34 <= Bank; offset++)
        {
            var code = First[offset..];
            if (code is not [0xA6, _, 0xBD, _, >= 0x80, 0x85, var bank, 0xA5, _, 0x0A, 0xAA, 0xBD, _, _,
                0x85, var low, 0xBD, _, _, 0x85, var high, 0xA0, 0, 0xB1, var pointer, 0x99, 0, < 8 and var page,
                0xC8, 0xD0, 0xF8, 0x4C, 0, var jump, ..] || code[1] != cursor || code[8] != cursor ||
                pointer != low || high != low + 1 || page != jump || Word(code[3..]) + count != Word(code[12..]) ||
                Word(code[17..]) != Word(code[12..]) + 1)
            {
                continue;
            }
            var table = Word(code[3..]) - 0x8000;
            if (table + count * 3 > Bank)
            {
                return false;
            }
            var service = -1;
            for (var index = 0; index < count; index++)
            {
                var entry = Word(First[(table + count + 2 * index)..]) - 0x8000;
                if (First[table + index] >= Program.Length / Bank || entry < 0 ||
                    First[entry..] is not [0xA5, var input, 0x20, _, < 8, 0x4C or 0x6C, _, >= 0x80, ..] ||
                    input != bank || service >= 0 && service != Word(First[(entry + 3)..]))
                {
                    return false;
                }
                service = Word(First[(entry + 3)..]);
            }
            return true;
        }
        return false;
    }

    public byte[][] Numeric()
    {
        if (Program.Length % Bank != 0 || !NumericBank(First, out var bank) || bank == 0 ||
            bank >= Program.Length / Bank)
        {
            return [];
        }
        var menu = Program.Slice(bank * Bank, Bank);
        if (!NumericBank(menu, out var selected) || selected != bank)
        {
            return [];
        }
        for (var offset = 0; offset + 34 <= menu.Length; offset++)
        {
            var keys = menu[offset..];
            if (keys is not [0x20, _, >= 0x80, 0x20, _, >= 0x80, 0xB0, 0xF8, 0xA5, var cursor,
                0xC9, >= 48 and <= 55 and var first, 0x90, _, 0xC9, <= 58 and var end, 0xB0, _, ..] ||
                end - first < 4)
            {
                continue;
            }
            var seen = new HashSet<byte>();
            for (var branch = 18; branch + 4 <= keys.Length && keys[branch..] is [0xC9, _, 0xD0 or 0xF0, _, ..]; branch += 4)
            {
                var digit = keys[branch + 1];
                if (digit < first || digit >= end || !seen.Add(digit))
                {
                    return [];
                }
            }
            if (seen.Count >= 4)
            {
                return Games(bank * Bank + offset + 3, end - first, first, [0x85, cursor, 0xEA]);
            }
        }
        return [];
    }

    private bool NumericBank(ReadOnlySpan<byte> page, out int bank)
    {
        bank = 0;
        var reset = Word(page[^4..]) - 0x8000;
        if (reset < 0 || page[reset..] is not [0x78, 0xD8, 0xA2, 0, 0xBD, _, _, 0x9D, 0, < 8 and var ram,
            0xE8, 0xE0, >= 21, 0x90, 0xF5, 0x4C, 0, var jump, 0xA9, 0xFF, 0x8D, 0, 0xC0, 0xA9, 12,
            0x8D, 0, 0x80, 0x8D, 0, 0xA0, 0xA9, var selector, 0x8D, 0, 0xE0, ..] ||
            ram != jump || Word(page[(reset + 5)..]) != reset + 0x8000 + 18)
        {
            return false;
        }
        bank = (selector & 0x3F) >> 1;
        return true;
    }

    private byte[][] Games(int offset, int count, int first, ReadOnlySpan<byte> tail)
    {
        var builder = new GameImage();
        var games = new byte[count][];
        for (var index = 0; index < count; index++)
        {
            var game = builder.Create(cartridge.MapperNumber, cartridge.VerticalMirroring, Program, []);
            var launch = game.AsSpan(16 + offset);
            launch[0] = 0xA9;
            launch[1] = (byte)(index + first);
            tail.CopyTo(launch[2..]);
            builder.ConfigureInput(game, game.AsSpan(16));
            games[index] = game;
        }
        return games;
    }

    private int Word(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code);
}
