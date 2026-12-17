using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class InlineSplit(NromCartridge cartridge)
{
    public byte[][] Extract()
    {
        var program = cartridge.ProgramRom.Span;
        var count = program.Length / 16384;
        if (program.Length % 16384 != 0 || count is < 2 or > 16 || cartridge.CharacterRom.Length % 8192 != 0)
        {
            return [];
        }
        for (var offset = 0; offset < program.Length; offset += 16384)
        {
            var page = program.Slice(offset, 16384);
            if (cartridge.MapperNumber == 200)
            {
                return FixedRoutines(page, count);
            }
            var games = IndexedRoutines(page, count);
            if (games.Length > 0)
            {
                return games;
            }
            games = ImmediateRoutines(page, count);
            if (games.Length > 0)
            {
                return games;
            }
        }
        return [];
    }

    private byte[][] FixedRoutines(ReadOnlySpan<byte> page, int count)
    {
        ReadOnlySpan<byte> values = [0, 1, 2, 3, 4, 5, 6, 7];
        for (var baseOffset = 0; baseOffset + 32 <= page.Length; baseOffset++)
        {
            if (!page[baseOffset..].StartsWith(values))
            {
                continue;
            }
            var records = new List<(ushort, byte, ushort)>();
            var used = new HashSet<int>();
            for (var offset = baseOffset + 16; offset + 16 <= page.Length; offset += 16)
            {
                var routine = page.Slice(offset, 16);
                if (routine[10] != 0x4C)
                {
                    break;
                }
                if (routine is [0xA9, _, 0x20, _, _, ..])
                {
                    routine = routine[5..];
                }
                if (routine is not [0xA9, var value, 0x8D, ..])
                {
                    break;
                }
                var address = Word(routine[3..]);
                if (address < 0x8000 || (address & 0x3FFF) != baseOffset + value || value > 7)
                {
                    break;
                }
                if (used.Add(address % count))
                {
                    records.Add((address, value, Word(page[(offset + 11)..])));
                }
                if (records.Count == count)
                {
                    return new MappedGame(cartridge).Launch(records);
                }
            }
        }
        return [];
    }

    private byte[][] IndexedRoutines(ReadOnlySpan<byte> page, int count)
    {
        for (var offset = 0; offset + 12 <= page.Length; offset++)
        {
            var lookup = page[offset..];
            if (lookup is not [0xA8, 0xB9, _, _, 0x85, 1, 0xB9, _, _, 0x85, 0, 0x60, ..])
            {
                continue;
            }
            var high = Word(lookup[2..]);
            var low = Word(lookup[7..]);
            if (high < 0x8000 || low != high + count || (high & 0x3FFF) + 3 * count > page.Length)
            {
                continue;
            }
            var table = page[(high & 0x3FFF)..];
            var records = new List<(ushort, byte, ushort)>();
            for (var index = 0; index < count; index++)
            {
                var routine = (table[index] << 8) | table[index + count];
                var code = page[(routine & 0x3FFF)..];
                if (routine < 0x8000 || code is not [0xBD, _, _, 0x9D, _, _, 9, 0x50, 0x8D, 0, 0x50, ..] ||
                    Word(code[1..]) != low + count || Word(code[4..]) != low + count)
                {
                    break;
                }
                var branch = code[11..] switch
                {
                    [0x4C, _, _, ..] => 11,
                    [0xAD, _, _, 0x8D, _, < 8, 0x4C, _, _, ..] => 17,
                    _ => throw new InvalidDataException("Invalid indexed game launch.")
                };
                records.Add(((ushort)(low + count + index), table[count * 2 + index], Word(code[(branch + 1)..])));
            }
            if (records.Count == count)
            {
                return new MappedGame(cartridge).Launch(records);
            }
        }
        return [];
    }

    private byte[][] ImmediateRoutines(ReadOnlySpan<byte> page, int count)
    {
        var records = new List<(ushort, byte, ushort)>();
        var used = new HashSet<int>();
        var last = -1;
        for (var offset = 0; offset + 8 <= page.Length; offset++)
        {
            var routine = page[offset..];
            if (routine is not [0xA9, var value, 0x8D, _, >= 0x80, 0x4C, _, >= 0x80, ..] ||
                (Word(routine[3..]) & 0x3FFF) != offset + 1 || (value >> 2) >= count)
            {
                continue;
            }
            if (offset - last > 32)
            {
                used.Clear();
                records.Clear();
            }
            last = offset;
            if (used.Add(value >> 2))
            {
                records.Add((Word(routine[3..]), value, Word(routine[6..])));
            }
            if (records.Count == count)
            {
                return new MappedGame(cartridge).Launch(records);
            }
        }
        return [];
    }

    private ushort Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
