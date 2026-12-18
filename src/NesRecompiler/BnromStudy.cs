using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class BnromStudy
{
    private const int Bank = 32768;

    public byte[][] Extract(ReadOnlySpan<byte> program, bool vertical)
    {
        var first = program[..Bank];
        var menu = program[^Bank..];
        var start = Word(first[^4..]) - 0x8000 - 8;
        if (start < 0 || start + 24 > Bank - 6 || Word(first[^6..]) != 0x0100 ||
            first[start..] is not [0xA9, 3, 0x8D, 0xF3, 0xFF, 0x4C, _, >= 0x80,
                0xA2, 0, 0xBD, _, _, 0x9D, 0, < 8 and var page, 0xE8, 0xE0, 8, 0xD0, 0xF5, 0x4C, 0, _, ..] ||
            first[start + 23] != page || Word(first[(start + 11)..]) != start + 0x8000 ||
            (first[0x7FF3] & 3) != 3)
        {
            return [];
        }
        for (var offset = 0; offset + 78 <= menu.Length; offset++)
        {
            var code = menu[offset..];
            if (code is not [0xA5, _, 0xD0, 23, ..] || !Arm(code[4..]) || !Arm(code[31..]) ||
                code[27..] is not [0xC9, 1, 0xD0, 23, ..] ||
                code[54..] is not [0xA9, 0, 0x8D, 0xF0, 0xFF, 0x4C, _, >= 0x80, 0xA2, 0, 0xBD, _, _,
                    0x9D, 0, < 8 and var destination, 0xE8, 0xE0, >= 62, 0xD0, 0xF5, 0x4C, 0, _, ..] ||
                Word(code[65..]) != 0x8000 + offset || code[77] != destination ||
                Word(code[25..]) == Word(code[52..]) || Word(code[60..]) >= 0xFFFA)
            {
                continue;
            }
            var image = new GameImage();
            var games = new byte[3][];
            for (var index = 0; index < games.Length; index++)
            {
                games[index] = image.Create(34, vertical, program, []);
                var bank = games[index].AsSpan(16, Bank);
                var entry = Word(code[60..]);
                if (index < 2)
                {
                    code.Slice(9 + 27 * index, 18).CopyTo(bank[start..]);
                    entry = 0x8000 + start;
                }
                BinaryPrimitives.WriteUInt16LittleEndian(bank[^4..], (ushort)entry);
            }
            return games;
        }
        return [];
    }

    private bool Arm(ReadOnlySpan<byte> code) => code is
        [0xA9, 0, 0x8D, 0xF0, 0xFF, 0xA9, 0x4C, 0x8D, 0, 1, 0xA9, _, 0x8D, 1, 1, 0xA9, >= 0x80,
            0x8D, 2, 1, 0x4C, _, >= 0x80, ..];

    private int Word(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code);
}
