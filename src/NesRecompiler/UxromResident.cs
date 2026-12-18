using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class UxromResident
{
    public byte[][] Extract(ReadOnlySpan<byte> program, bool vertical)
    {
        var menu = program[^16384..];
        var reset = Word(menu[^4..]);
        if (reset is < 0xC000 or >= 0xFFFA)
        {
            return [];
        }
        for (var offset = reset - 0xC000; offset + 13 <= menu.Length; offset++)
        {
            if (menu[offset..] is not [0xA2, 0, 0xBD, _, >= 0xC0, 0x9D, 0, < 8 and var page, 0xE8,
                0xE0, >= 31 and var length, 0xD0, 0xF5, ..])
            {
                continue;
            }
            var source = Word(menu[(offset + 3)..]) - 0xC000;
            if (source + length > menu.Length)
            {
                continue;
            }
            var code = menu[source..];
            if (code is not [0x98, 0x48, 0xA5, var cursor, 0x0A, 0xA8, 0xB9, _, >= 0xC0, 0x8D, 29, _,
                0xB9, _, >= 0xC0, 0x8D, 30, _, 0xA4, _, 0xB9, _, >= 0xC0, 0x8D, 1, 0x60,
                0x68, 0xA8, 0x4C, 0, 0, ..] || code[11] != page || code[17] != page || code[19] != cursor ||
                Word(code[13..]) != Word(code[7..]) + 1 ||
                menu[offset..].IndexOf((ReadOnlySpan<byte>)[0xA5, cursor, 0x4C, 0, page]) < 0)
            {
                continue;
            }
            var selectors = menu[(Word(code[21..]) - 0xC000)..];
            var entries = menu[(Word(code[7..]) - 0xC000)..];
            if (entries.Length < 16 || selectors.Length < 8)
            {
                return [];
            }
            for (var index = 0; index < 8; index++)
            {
                if ((selectors[index] & 0xDF) != 0x40 + index)
                {
                    return [];
                }
            }
            var entry = Word(entries);
            if (entry < 0xC000 || entry == reset || menu[(entry - 0xC000)..] is not
                [0xD8, 0x78, 0xAD, 2, 0x20, 0x10, 0xFB, 0xAD, 2, 0x20, 0x10, 0xFB, ..])
            {
                return [];
            }
            return [new GameImage().Create(2, vertical, program, [], entry)];
        }
        return [];
    }

    private int Word(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code);
}
