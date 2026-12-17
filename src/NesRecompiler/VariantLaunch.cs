using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class VariantLaunch(NromCartridge cartridge)
{
    private readonly MappedGame mapping = new(cartridge);

    public byte[] Extract(byte graphics, byte program, ReadOnlySpan<byte> setup)
    {
        var mapper = mapping.CreateMapper();
        var graphicsMode = (byte)(graphics & 0xE0);
        var graphicsPage = (byte)(0xF0 | ((graphics >> 2) & 7));
        mapper.Write((ushort)(0x8000 | graphicsMode), 0, 0);
        mapper.Write((ushort)(0xFF00 | graphicsPage), 0, 0);
        var source = (ushort)(0xC000 | ((graphics & 1) << 13));
        var characters = mapper.ProgramOffset(source);
        var mode = (ushort)(0x8000 | ((graphics & 2) << 7) | program);
        var page = (byte)(0xF8 | ((program >> 2) & 7));
        mapper.Write(mode, 0, 0);
        mapper.Write((ushort)(0xFF00 | page), 0, 0);
        var entry = BinaryPrimitives.ReadUInt16LittleEndian(cartridge.ProgramRom.Span[mapper.ProgramOffset(0xFFFC)..]);
        if (entry is < 0x8000 or >= 0xFFFA)
        {
            throw new InvalidDataException("Missing game reset target.");
        }
        var code = new List<byte>();
        byte[] game;
        if ((mode & 0x102) == 0x102)
        {
            var first = mapper.ProgramOffset(0xC000) & ~0x1FFFF;
            if (first + 131072 > cartridge.ProgramRom.Length || characters < first || characters + 8192 > first + 131072)
            {
                throw new InvalidDataException("Graphics outside selected bank group.");
            }
            var group = cartridge.ProgramRom.Span.Slice(first, 131072);
            game = new GameImage().Create(221, mapper.Vertical, group, [], entry);
            code.AddRange([0x8D, graphicsMode, 0x80, 0x8D, graphicsPage, 0xFF,
                0xA9, (byte)(source >> 8), 0x85, 9, 0xA9, 0, 0x85, 8, 0x8D, 6, 0x20, 0x8D, 6, 0x20,
                0xA2, 32, 0xA0, 0, 0xB1, 8, 0x8D, 7, 0x20, 0xC8, 0xD0, 0xF8, 0xE6, 9, 0xCA, 0xD0, 0xF3,
                0x8D, (byte)mode, (byte)(mode >> 8), 0x8D, page, 0xFF]);
        }
        else
        {
            game = new GameImage().Create(0, mapper.Vertical, mapping.Program(mapper),
                cartridge.ProgramRom.Span.Slice(characters, 8192));
            if (setup.IsEmpty)
            {
                return game;
            }
        }
        code.AddRange([0xA2, 0xFF, 0x9A]);
        while (!setup.IsEmpty)
        {
            var length = setup switch
            {
                [0xA2 or 0xA9 or 0x85, _, ..] => 2,
                [0x8D, _, < 8, ..] or [0x8D, 0 or 1, 0x20, ..] => 3,
                _ => throw new InvalidDataException("Unsupported variant initialization.")
            };
            code.AddRange(setup[..length]);
            setup = setup[length..];
        }
        code.AddRange([0x4C, (byte)entry, (byte)(entry >> 8)]);
        return new RamLaunch().WithStartup(game, code.ToArray());
    }
}
