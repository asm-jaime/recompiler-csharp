using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class KeyboardDirectory
{
    public byte[][] Extract(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, bool vertical)
    {
        var reset = BinaryPrimitives.ReadUInt16LittleEndian(program[^4..]);
        if (reset < 0x8000 || program[(reset - 0x8000)..] is not
            [0xA9, 0, 0x8D, 0xFE, 0x7F, 0x8D, 1, 0x20, 0x4C, _, >= 0x80, ..])
        {
            return [];
        }
        for (var offset = 0; offset + 29 <= program.Length; offset++)
        {
            var code = program[offset..];
            if (code is not [0xA9, 14, 0x8D, 1, 0x20, 0x20, _, >= 0x80, 0xC9, 0x31, 0x90, 0xF9,
                0xC9, >= 0x33 and <= 0x3A and var limit, 0xB0, 0xF5, 0x29, 15, 0x0A, 0xAA,
                0xBD, _, >= 0x80, 0x48, 0xBD, _, >= 0x80, 0x48, 0x60, ..])
            {
                continue;
            }
            var table = BinaryPrimitives.ReadUInt16LittleEndian(code[21..]);
            var count = limit - 0x31;
            if (table != offset + 27 + 0x8000 || BinaryPrimitives.ReadUInt16LittleEndian(code[25..]) != table + 1 ||
                code.Length < 29 + count * 2)
            {
                continue;
            }
            var games = new byte[count][];
            for (var index = 0; index < count; index++)
            {
                var entry = BinaryPrimitives.ReadUInt16BigEndian(code[(29 + index * 2)..]) + 1;
                if (entry is < 0x8000 or >= 0xFFFA)
                {
                    return [];
                }
                var image = new GameImage();
                var game = image.Create(0, vertical, program, characters);
                var start = game.AsSpan(16 + offset);
                start[0] = 0x4C;
                BinaryPrimitives.WriteUInt16LittleEndian(start[1..], (ushort)entry);
                image.ConfigureInput(game, program);
                games[index] = game;
            }
            return games;
        }
        return [];
    }
}
