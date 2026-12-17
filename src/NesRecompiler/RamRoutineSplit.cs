using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class RamRoutineSplit(NromCartridge cartridge)
{
    private const int Page = 16384;
    private readonly MappedGame mapped = new(cartridge);

    public byte[][] Extract()
    {
        var program = cartridge.ProgramRom.Span;
        for (var bank = 0; bank + Page <= program.Length; bank += Page)
        {
            var menu = program.Slice(bank, Page);
            for (var offset = 0; offset + 26 <= Page; offset++)
            {
                var code = menu[offset..];
                if (code is not [0xA5, _, 0x0A, 0xA8, 0xB9, _, _, 0x85, 0, 0xC8, 0xB9, _, _, 0x85, 1, 0xA0, 0,
                    0xA2, 0, 0xB1, 0, 0x9D, 0, 4, 0xC9, 0xFF, ..] || !code.Slice(5, 2).SequenceEqual(code.Slice(11, 2)))
                {
                    continue;
                }
                var table = Pointer(code[5..]);
                if (table + 2 > Page)
                {
                    throw new InvalidDataException("Truncated launch pointers.");
                }
                var first = Pointer(menu[table..]);
                var length = first - table;
                if (length is < 4 or > 256 || length % 2 != 0)
                {
                    throw new InvalidDataException("Invalid launch pointer count.");
                }
                var games = new List<byte[]>();
                for (var index = table; index < first; index += 2)
                {
                    var pointer = Pointer(menu[index..]);
                    if (pointer < first)
                    {
                        throw new InvalidDataException("Invalid launch pointer.");
                    }
                    var game = Launch(menu[pointer..]);
                    if (!games.Any(previous => previous.AsSpan().SequenceEqual(game)))
                    {
                        games.Add(game);
                    }
                }
                return games.ToArray();
            }
        }
        return [];
    }

    private int Pointer(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code) & 0x3FFF;

    public byte[] Launch(ReadOnlySpan<byte> routine, ReadOnlySpan<byte> graphics = default)
    {
        if (routine is not [0x8D, _, >= 0x80, ..])
        {
            throw new InvalidDataException("Expected a bank write at the start of the launch routine.");
        }
        var mapper = mapped.CreateMapper();
        mapper.Write(BinaryPrimitives.ReadUInt16LittleEndian(routine[1..]), 0, 0);
        var code = routine[3..];
        var position = 0;
        while (position < 250 && code[position..] is not [0x4C, _, >= 0x80, ..])
        {
            position += code[position..] switch
            {
                [0x78 or 0xD8 or 0x9A, ..] => 1,
                [0xA9 or 0xA2 or 0xA0 or 0x85, _, ..] => 2,
                [0x8D, _, < 8, ..] => 3,
                [0xAD, 2, 0x20, 0x10, 0xFB, ..] => 5,
                _ => throw new InvalidDataException("Unknown instructions in launch routine.")
            };
        }
        if (position >= 250 || cartridge.MapperNumber == 214 && code[(position + 3)..] is not [0xFF, 0xFF, ..])
        {
            throw new InvalidDataException("Unterminated launch routine.");
        }
        var target = BinaryPrimitives.ReadUInt16LittleEndian(code[(position + 1)..]);
        byte[] game;
        if (graphics.IsEmpty)
        {
            game = mapped.Extract(mapper, target);
        }
        else
        {
            game = new GameImage().Create(0, mapper.Vertical, mapped.Program(mapper), graphics, target);
        }
        if (position == 0)
        {
            return game;
        }
        return new RamLaunch().WithStartup(game, code[..(position + 3)]);
    }
}
