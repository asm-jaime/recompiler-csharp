using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class CharacterDirectorySplit(NromCartridge cartridge)
{
    private readonly MappedGame mapped = new(cartridge);

    public byte[][] Extract()
    {
        var program = cartridge.ProgramRom.Span;
        for (var offset = 0; offset + 11 <= program.Length; offset++)
        {
            var copy = program[offset..];
            if (copy is not [0xA9, <= 0x1C and var page, 0x20, _, 0, 0x8D, _, >= 0x80, 0x4C, 0, < 8 and var destination, ..])
            {
                continue;
            }
            var mapper = mapped.CreateMapper();
            for (var position = offset - 5; position >= Math.Max(0, offset - 32); position--)
            {
                if (program[position..] is [0xA9, var value, 0x8D, _, >= 0x80, ..])
                {
                    mapper.Write(BinaryPrimitives.ReadUInt16LittleEndian(program[(position + 3)..]), value, 0);
                    break;
                }
            }
            var start = mapper.CharacterOffset((ushort)(page << 8));
            if (start >= 0 && start + 1024 <= cartridge.CharacterRom.Length)
            {
                var games = Directory(cartridge.CharacterRom.Span.Slice(start, 1024), destination << 8);
                if (games.Length != 0)
                {
                    return games;
                }
            }
        }
        return [];
    }

    private byte[][] Directory(ReadOnlySpan<byte> menu, int origin)
    {
        for (var offset = 0; offset + 28 <= menu.Length; offset++)
        {
            var code = menu[offset..];
            if (code is not [0xA5, var cursor, 0x8D, _, _, 0x0A, 0x65, var add, 0xAA, 0xBD, _, _, 0x85, var low,
                0xE8, 0xBD, _, _, 0x85, var high, 0xE8, 0xBD, _, _, 0xAA, 0x9D, 0, >= 0x80, ..] ||
                cursor != add || high != low + 1 || !code.Slice(10, 2).SequenceEqual(code.Slice(16, 2)) ||
                !code.Slice(10, 2).SequenceEqual(code.Slice(22, 2)))
            {
                continue;
            }
            var table = BinaryPrimitives.ReadUInt16LittleEndian(code[10..]) - origin;
            var count = 0;
            for (var index = 0; index + 7 <= offset; index++)
            {
                if (menu[index..] is [0xA9, < 85 and var last, 0x85, var target, 0x4C, _, < 8, ..] && target == cursor)
                {
                    count = Math.Max(count, last + 1);
                }
            }
            if (count < 2 || table < 0 || table + 3 * count > menu.Length)
            {
                throw new InvalidDataException("Invalid game directory in CHR.");
            }
            var records = new (ushort, byte, ushort)[count];
            for (var index = 0; index < count; index++)
            {
                var row = menu[(table + index * 3)..];
                records[index] = ((ushort)((code[27] << 8) | row[2]), 0, BinaryPrimitives.ReadUInt16LittleEndian(row));
            }
            return mapped.Launch(records);
        }
        return [];
    }
}
