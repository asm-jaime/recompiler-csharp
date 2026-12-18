using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class Mmc3PairMenu
{
    public byte[][] Extract(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, bool vertical)
    {
        for (var index = 0; index + 26 <= program.Length; index++)
        {
            var copy = program[index..];
            if (copy is not [0xA5, _, 0x0A, 0xAA, 0xBD, _, >= 0x80, 0x85, var low, 0xBD, _, >= 0x80,
                0x85, var high, 0xA0, 0, 0xB1, var pointer, 0x99, 0, < 8 and var page, 0xC8, 0xC0,
                var size, 0xD0, 0xF6, ..] || low != pointer || low + 1 != high ||
                Word(copy[5..]) + 1 != Word(copy[10..]) ||
                copy[..Math.Min(copy.Length, 80)].IndexOf((ReadOnlySpan<byte>)[0x4C, 0, page]) < 0)
            {
                continue;
            }
            var bank = program.Slice(index & ~8191, 8192);
            var table = Word(copy[5..]) & 8191;
            if (table + 4 > bank.Length)
            {
                continue;
            }
            var first = Launch(bank, Word(bank[table..]), size);
            var second = Launch(bank, Word(bank[(table + 2)..]), size);
            if (first is null || second is null || first.Value.Group == second.Value.Group)
            {
                continue;
            }
            var games = new List<byte[]>();
            foreach (var (group, entry) in new[] { first.Value, second.Value })
            {
                games.Add(new GameImage().Create(291, vertical, program.Slice(group * 131072, 131072),
                    characters.Slice(group * 262144, 262144), entry));
            }
            return games.ToArray();
        }
        return [];
    }

    private (int Group, ushort Entry)? Launch(ReadOnlySpan<byte> bank, ushort address, byte size)
    {
        var offset = address & 8191;
        if (address < 0x8000)
        {
            return null;
        }
        var code = bank.Slice(offset, Math.Min(size, bank.Length - offset));
        if (code is not [0xA9, 0x80 or 0xC0, 0x8D, 0, 0x60, ..])
        {
            return null;
        }
        var block = code[1];
        code = code[5..];
        if (code is [0xA2, 0xFF, 0x9A, 0xA9, 0, 0x8D, 1, 0x20, 0x8D, 0, 0x20,
            0xA9, var value, 0x8D, 0, 0x60, ..] && value == block)
        {
            code = code[16..];
        }
        while (code is [0xEA, ..])
        {
            code = code[1..];
        }
        if (code is [0x4C, _, >= 0x80, ..])
        {
            return ((block & 64) >> 6, Word(code[1..]));
        }
        return null;
    }

    private ushort Word(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes);
}
