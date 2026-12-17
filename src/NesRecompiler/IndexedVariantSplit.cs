using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class IndexedVariantSplit(NromCartridge cartridge)
{
    private ReadOnlySpan<byte> Directory => cartridge.ProgramRom.Span[..32768];

    public byte[][] Extract()
    {
        ReadOnlySpan<byte> select = [0xBD, 0x60, 6, 0x8D, 0xFB, 2, 0xBD, 0xA0, 6, 0x8D, 0xFC, 2,
            0xBD, 0xE0, 6, 0x8D, 0xFD, 2, 0xBD, 0xC0, 6, 0x8D, 0xFE, 2, 0xBD, 0x80, 6, 0x8D, 0xFF, 2,
            0xA9, 0xE0, 9, 0x0A, 0x8D];
        if (Directory.IndexOf(select) < 0)
        {
            return [];
        }
        for (var offset = 0; offset + 21 <= Directory.Length; offset++)
        {
            var code = Directory[offset..];
            if (code is not [0xB9, 0x40, 0, 0x85, 1, 0xA9, var low, 0x85, 8, 0xA9, >= 0x80, 0x85, 9,
                0xA5, _, 0x0A, 0x18, 0x65, 9, 0x85, 9, ..])
            {
                continue;
            }
            var address = (code[10] << 8) | low;
            var origin = address & 0xC000;
            var directory = address - origin;
            var menu = Directory[..(0x10000 - origin)];
            var count = Word(menu[1..]);
            if (count < 2 || directory + 2 + count * 2 > menu.Length || Word(menu[directory..]) != 0xAAAA)
            {
                throw new InvalidDataException("Invalid variant directory.");
            }
            var descriptors = Descriptors(menu, origin);
            return Choices(menu, origin, directory + 2, count, descriptors);
        }
        return [];
    }

    private int Descriptors(ReadOnlySpan<byte> menu, int origin)
    {
        ReadOnlySpan<byte> pattern = [0xB1, 8, 0x85, 14, 0xC8, 0xB1, 8, 0x85, 15, 0xA0, 0, 0xB1, 14];
        var start = menu.IndexOf(pattern);
        if (start >= 0)
        {
            var code = menu[(start + pattern.Length)..];
            if (code is [0xC9, 0x24, ..])
            {
                return -1;
            }
            if (code is [0x0A, 0xAA, 0xBD, _, >= 0x80, 0x85, 4, 0xBD, _, >= 0x80, 0x85, 5, ..] &&
                Word(code[8..]) == Word(code[3..]) + 1 && Word(code[3..]) >= origin)
            {
                return Word(code[3..]) - origin;
            }
        }
        throw new InvalidDataException("Missing bank descriptor lookup.");
    }

    private byte[][] Choices(ReadOnlySpan<byte> menu, int origin, int directory, int count, int descriptors)
    {
        var games = new List<byte[]>();
        var launch = new VariantLaunch(cartridge);
        var seen = new HashSet<(byte, byte, string)>();
        var extraBank = menu.IndexOf((ReadOnlySpan<byte>)[0xB1, 4, 0x0A, 9, 0x80, 0x9D, 0xA0, 6]) >= 0;
        for (var index = 0; index < count; index++)
        {
            var record = At(menu, origin, directory + index * 2);
            ReadOnlySpan<byte> registers;
            ReadOnlySpan<byte> setup;
            if (descriptors >= 0)
            {
                var descriptor = At(menu, origin, descriptors + record[0] * 2);
                registers = AfterLabel(descriptor);
                if (extraBank && registers is not [_, _, 0, ..])
                {
                    throw new InvalidDataException("Unmapped variant chip.");
                }
                setup = AfterLabel(record[1..]);
            }
            else
            {
                registers = AfterLabel(record);
                setup = registers[Math.Min(2, registers.Length)..];
            }
            if (registers.Length < 2)
            {
                throw new InvalidDataException("Truncated bank descriptor.");
            }
            var length = setup.IndexOf((byte)0xEA);
            if (length is < 0 or > 74)
            {
                throw new InvalidDataException("Unterminated variant setup.");
            }
            setup = setup[..length];
            if (seen.Add((registers[0], registers[1], Convert.ToHexString(setup))))
            {
                games.Add(launch.Extract(registers[0], registers[1], setup));
            }
        }
        return games.ToArray();
    }

    private ReadOnlySpan<byte> AfterLabel(ReadOnlySpan<byte> row)
    {
        var end = row[..Math.Min(256, row.Length)].IndexOf((byte)0x24);
        if (end < 0)
        {
            throw new InvalidDataException("Unterminated variant label.");
        }
        return row[(end + 1)..];
    }

    private ReadOnlySpan<byte> At(ReadOnlySpan<byte> menu, int origin, int position)
    {
        if (position + 2 > menu.Length || Word(menu[position..]) < origin)
        {
            throw new InvalidDataException("Variant pointer outside the directory bank.");
        }
        return menu[(Word(menu[position..]) - origin)..];
    }

    private ushort Word(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes);
}
