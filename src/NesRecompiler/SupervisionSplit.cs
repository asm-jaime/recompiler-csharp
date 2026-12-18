using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class SupervisionSplit
{
    private const int MenuSize = 32768;
    private const int ProgramSize = 131072;

    public byte[][] Extract(ReadOnlySpan<byte> program)
    {
        foreach (var offset in new[] { 0, program.Length - MenuSize })
        {
            var menu = program.Slice(offset, MenuSize);
            ReadOnlySpan<byte> enter = [0x8E, 0, 0x60, 0x6C, 0xFC, 0xFF];
            if (menu.IndexOf(enter) < 0)
            {
                continue;
            }
            for (var index = 0; index + 29 <= menu.Length; index++)
            {
                var code = menu[index..];
                if (code is not [0x8E, 0, 0x60, 0xAD, 0, 0x70, 0x85, var low, 0xAD, 1, 0x70, 0x85, var high,
                    0x8E, _, 1, 0xA0, 0, 0xB9, _, >= 0x80, 0xC5, var first, 0xD0, _, 0xB9, _, >= 0x80, 0xC5, var second, ..] ||
                    first != low || second != high)
                {
                    continue;
                }
                var address = BinaryPrimitives.ReadUInt16LittleEndian(code[19..]);
                ReadOnlySpan<byte> flags = [0x19, (byte)(address + 2), (byte)((address + 2) >> 8), 9, 0x10, 0xAA];
                if (BinaryPrimitives.ReadUInt16LittleEndian(code[26..]) != address + 1 || menu.IndexOf(flags) < 0)
                {
                    continue;
                }
                var start = 0;
                if (offset == 0)
                {
                    start = MenuSize;
                }
                return Games(program.Slice(start, program.Length - MenuSize), menu[(address - 0x8000)..]);
            }
        }
        return [];
    }

    private byte[][] Games(ReadOnlySpan<byte> program, ReadOnlySpan<byte> signatures)
    {
        var count = program.Length / ProgramSize;
        if (count > 16 || signatures.Length < count * 4)
        {
            throw new InvalidDataException("Incomplete Supervision signature table.");
        }
        var games = new byte[count][];
        var seen = new HashSet<int>();
        for (var index = 0; index < count; index++)
        {
            var group = program.Slice(index * ProgramSize, ProgramSize);
            var id = group.Slice(ProgramSize - 4096, 2);
            for (var position = 0; position < count; position++)
            {
                var signature = signatures.Slice(position * 4, 4);
                if (signature[..2].SequenceEqual(id) && seen.Add(position))
                {
                    games[index] = new GameImage().Create(2, (signature[2] & 32) == 0, group, [], submapper: 1);
                    break;
                }
            }
            if (games[index] is null)
            {
                throw new InvalidDataException("Missing Supervision game signature.");
            }
        }
        return games;
    }
}
