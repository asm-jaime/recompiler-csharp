using System.Buffers.Binary;
using System.Globalization;

namespace NesRecompiler;

public sealed class CamericaSplit
{
    private const int HeaderSize = 16;
    private const int GroupSize = 16 * 16384;

    internal byte[][] Discover(ReadOnlySpan<byte> program, byte flags)
    {
        if (program.Length is < 2 * GroupSize or > 8 * GroupSize || program.Length % GroupSize != 0)
        {
            throw new InvalidDataException("Expected complete 256 KiB Camerica groups.");
        }
        var count = program.Length / GroupSize;
        string[]? slots = null;
        for (var bank = 0; bank < 16; bank++)
        {
            var code = program.Slice(bank * 16384, 16384);
            for (var offset = 3; offset + 6 <= code.Length; offset++)
            {
                if (code[offset] != 0x8D || code[offset + 2] is < 0x80 or > 0x9F)
                {
                    continue;
                }
                var address = SelectionTable(code[..offset]);
                if (address < 0x8000 || (address & 0x3FFF) + count > 16384)
                {
                    continue;
                }
                var tableBank = bank;
                if (address >= 0xC000)
                {
                    tableBank = 15;
                }
                var table = program.Slice(tableBank * 16384 + (address & 0x3FFF), count);
                var order = ReadOrder(table, code[(offset + 3)..]);
                if (order is null)
                {
                    continue;
                }
                if (slots is not null && !slots.SequenceEqual(order))
                {
                    throw new InvalidDataException("Conflicting Camerica menu dispatch tables.");
                }
                slots = order;
            }
        }
        if (slots is null)
        {
            throw new InvalidDataException("Cannot establish independent Camerica entries from the menu dispatch.");
        }
        var image = new byte[HeaderSize + program.Length];
        "NES\x1A"u8.CopyTo(image);
        image[4] = (byte)(program.Length / 16384);
        image[6] = (byte)(0x80 | (flags & 1));
        image[7] = 0x60;
        program.CopyTo(image.AsSpan(HeaderSize));
        return Extract(image, slots);
    }

    private int SelectionTable(ReadOnlySpan<byte> code)
    {
        if (code is [.., 0xB9 or 0xBD, var low, var high])
        {
            return low | (high << 8);
        }
        if (code is [.., 0xA9, var lower, 0x85, var pointer, 0xA9, var upper, 0x85, var next,
            0xAC, _, _, 0xB1, var source] && pointer == source && next == pointer + 1)
        {
            return lower | (upper << 8);
        }
        return -1;
    }

    private string[]? ReadOrder(ReadOnlySpan<byte> table, ReadOnlySpan<byte> dispatch)
    {
        var order = new string[table.Length];
        var seen = new HashSet<int>();
        for (var index = 0; index < table.Length; index++)
        {
            var value = table[index];
            var group = value & 7;
            if ((value & 8) == 0 || group >= table.Length || !seen.Add(group))
            {
                return null;
            }
            var jump = dispatch;
            if (jump is [0xC9, var expected, 0xF0 or 0xD0, 3, ..])
            {
                if ((value == expected) == (jump[2] == 0xF0))
                {
                    if (jump.Length < 7)
                    {
                        return null;
                    }
                    jump = jump[7..];
                }
                else
                {
                    jump = jump[4..];
                }
            }
            switch (jump)
            {
                case [0x6C, 0xFC, 0xFF, ..]:
                    order[index] = group.ToString(CultureInfo.InvariantCulture);
                    break;
                case [0x4C, var low, >= 0xC0 and var high, ..]:
                    order[index] = $"{group}@{high:X2}{low:X2}";
                    break;
                default:
                    return null;
            }
        }
        return order;
    }

    public byte[][] Extract(ReadOnlySpan<byte> image, string[] slots)
    {
        if (image.Length < HeaderSize || !image.StartsWith("NES\x1A"u8) ||
            (image[7] & 15) != 0 || ((image[7] & 0xF0) | (image[6] >> 4)) is not (71 or 104) ||
            (image[6] & 14) != 0 || image[5] != 0 || image[4] is < 32 or > 128 || image[4] % 16 != 0 ||
            image.Length != HeaderSize + image[4] * 16384)
        {
            throw new InvalidDataException("Expected a classic mapper 104 or 71 collection of 256 KiB PRG groups " +
                "with CHR RAM, fixed mirroring and no trainer, battery or trailing data.");
        }
        if (slots.Length == 0)
        {
            throw new InvalidDataException("Supply verified zero-based PRG groups in menu order, optionally GROUP@RESET.");
        }
        var games = new byte[slots.Length][];
        for (var index = 0; index < slots.Length; index++)
        {
            var fields = slots[index].Split('@');
            if (fields.Length > 2 || !int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture,
                out var group) || group >= image[4] / 16)
            {
                throw new InvalidDataException($"Invalid PRG group for slot {index + 1}.");
            }
            var game = new byte[HeaderSize + GroupSize];
            image[..4].CopyTo(game);
            game[4] = 16;
            game[6] = (byte)(0x70 | (image[6] & 1));
            game[7] = 0x40;
            image.Slice(HeaderSize + group * GroupSize, GroupSize).CopyTo(game.AsSpan(HeaderSize));
            var vector = game.AsSpan(game.Length - 4, 2);
            if (fields.Length == 2)
            {
                if (fields[1].Length != 4 || !ushort.TryParse(fields[1], NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture, out var reset))
                {
                    throw new InvalidDataException($"Expected a four-digit hexadecimal reset address for slot {index + 1}.");
                }
                BinaryPrimitives.WriteUInt16LittleEndian(vector, reset);
            }
            if (BinaryPrimitives.ReadUInt16LittleEndian(vector) is < 0xC000 or >= 0xFFFA)
            {
                throw new InvalidDataException($"Slot {index + 1} requires a verified reset address in the fixed bank.");
            }
            games[index] = game;
        }
        return games;
    }
}
