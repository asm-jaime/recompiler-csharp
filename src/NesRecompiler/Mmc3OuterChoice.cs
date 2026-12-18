using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class Mmc3OuterChoice
{
    private const int Page = 8192;

    public byte[][] Extract(int mapper, ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, bool vertical)
    {
        if (mapper == 121)
        {
            return Pair(program, characters, vertical);
        }
        for (var offset = program.Length - 131072; offset + 107 <= program.Length; offset++)
        {
            var patch = program[offset..];
            if (patch is not [0xA0, 0, 0xB9, _, >= 0x80, 0x99, 0, < 8 and var page, 0xC8, 0xC0, >= 18, 0xD0, 0xF5,
                0xA5, var cursor, 0xC9, 3, 0xF0, 44, 0xA5, _, 0xA8, 0xB9, _, _, 0x8D, 1, _,
                0xB9, _, _, 0x8D, 6, _, 0x4C, 0, _, ..] || patch[20] != cursor ||
                patch[27] != page || patch[33] != page || patch[36] != page)
            {
                continue;
            }
            var source = Word(patch[3..]);
            var code = patch[37..];
            if ((source & (Page - 1)) != (offset + 37) % Page || Word(patch[23..]) != source + 18 ||
                Word(patch[29..]) != source + 22 || code is not [0xA9, 0, 0x8D, 2, 0x50, 0xA9, 0, 0x8D, 3, 0x50,
                    0xA9, 0, 0x8D, 2, 0x80, 0x6C, 0xFC, 0xFF, ..] ||
                code[26..] is not [0xA0, 0, 0xB9, _, _, 0x99, 0, _, 0xC8, 0xC0, >= 28, 0xD0, 0xF5, 0x4C, 0, _,
                    0xA9, _, 0x8D, 2, 0x50, 0xA9, _, 0x8D, 3, 0x50, 0xA9, 0, 0x8D, 2, 0x80,
                    0xA0, 0xFF, 0xA2, 0xFF, 0xCA, 0xD0, 0xFD, 0x88, 0xD0, 0xF8, 0x4C, _, >= 0x80, ..] ||
                Word(code[29..]) != source + 42 || code[33] != page || code[41] != page ||
                code[43] != code[21] || code[48] != code[25])
            {
                continue;
            }
            var games = new byte[4][];
            var seen = new HashSet<int>();
            for (var slot = 0; slot < games.Length; slot++)
            {
                var low = code[18 + slot];
                var high = code[22 + slot];
                var group = ((low & 1) | (high >> 4));
                if (low is not (0xC0 or 0xC9) || high is not (0 or 0x20) || !seen.Add(group))
                {
                    return [];
                }
                var half = program.Slice(group * 131072, 131072);
                var reset = Word(half[^4..]);
                var entry = reset;
                if (slot == 3)
                {
                    entry = Word(code[68..]);
                    if (entry == reset)
                    {
                        return [];
                    }
                }
                if (entry is < 0x8000 or >= 0xFFFA)
                {
                    return [];
                }
                games[slot] = new GameImage().Create(4, vertical, half, characters.Slice(group * 131072, 131072), entry);
            }
            return games;
        }
        return [];
    }

    private byte[][] Pair(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, bool vertical)
    {
        var menu = program[^Page..];
        for (var offset = 0; offset + 32 <= menu.Length; offset++)
        {
            var code = menu[offset..];
            if (code is not [0xA5, var cursor, 0x0A, 0xAA, 0xBD, _, >= 0xE0, 0x85, var low,
                0xBD, _, >= 0xE0, 0x85, var high, 0xA0, 0, 0xB1, var pointer, 0x99, 0, < 8 and var page,
                0xC8, 0xC0, >= 10, 0xD0, 0xF6, 0xA2, 0, 0x8A, 0x4C, 0, var jump, ..] ||
                low + 1 != high || pointer != low || page != jump || Word(code[10..]) != Word(code[5..]) + 1 ||
                menu.IndexOf((ReadOnlySpan<byte>)[0xA5, cursor, 0xD0, 4, 0xA9, 2, 0x85, cursor, 0xC6, cursor]) < 0)
            {
                continue;
            }
            var table = Word(code[5..]) - 0xE000;
            if (table + 4 > menu.Length)
            {
                return [];
            }
            var games = new byte[2][];
            var seen = new HashSet<byte>();
            for (var slot = 0; slot < games.Length; slot++)
            {
                var handler = Word(menu[(table + slot * 2)..]) - 0xE000;
                if (handler < 0 || menu[handler..] is not [0xA9, 0 or 0x80, 0x8D, 0x80, 0x51, 0xEA, 0xEA,
                        0x4C, _, >= 0x80, ..] || !seen.Add(menu[handler + 1]))
                {
                    return [];
                }
                var entry = Word(menu[(handler + 8)..]);
                if (entry >= 0xFFFA)
                {
                    return [];
                }
                var start = menu[handler + 1] << 11;
                games[slot] = new GameImage().Create(121, vertical, program.Slice(start, 262144),
                    characters.Slice(start, 262144), entry);
            }
            return games;
        }
        return [];
    }

    private int Word(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code);
}
