using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class SelectorSplit(NromCartridge cartridge)
{
    public byte[][] Kaiser()
    {
        var count = cartridge.ProgramRom.Length / 16384;
        if (count is < 3 or > 16 || cartridge.CharacterRom.Length != count * 8192)
        {
            throw new InvalidDataException("Expected paired PRG and CHR banks on mapper 175.");
        }
        var menu = cartridge.ProgramRom.Span[..16384];
        ReadOnlySpan<byte> select = [0x8D, 0, 0xA0, 0x4A, 0x4A, 0x8D, 0, 0x80];
        var offset = menu.IndexOf(select);
        ReadOnlySpan<byte> reset = [0x6C, 0xFC, 0xFF];
        if (offset < 3 || menu[offset - 3] != 0xBD ||
            menu.Slice(offset, Math.Min(128, menu.Length - offset)).IndexOf(reset) < 0)
        {
            throw new InvalidDataException("Missing mapper 175 indexed reset.");
        }
        var pointer = BinaryPrimitives.ReadUInt16LittleEndian(menu[(offset - 2)..]);
        var start = pointer & 0x3FFF;
        if (pointer < 0x8000 || start + count - 1 > menu.Length)
        {
            throw new InvalidDataException("Mapper 175 table is outside the menu.");
        }
        var games = new List<byte[]>();
        var selection = new MappedGame(cartridge);
        var used = new HashSet<int> { 0 };
        foreach (var selector in menu.Slice(start, count - 1))
        {
            var mapper = selection.CreateMapper();
            mapper.Write(0xA000, selector, 0);
            mapper.Write(0x8000, (byte)(selector >> 2), 1);
            mapper.BeforeProgramRead(0xFFFC);
            if ((selector & 15) >= count || !used.Add(mapper.ProgramOffset(0xC000)))
            {
                throw new InvalidDataException("Repeated or out-of-range mapper 175 selection.");
            }
            games.Add(selection.Extract(mapper));
        }
        return games.ToArray();
    }

    public byte[][] Caltron()
    {
        if (cartridge.ProgramRom.Length % 32768 != 0 || cartridge.ProgramRom.Length > 8 * 32768 ||
            cartridge.CharacterRom.Length != 16 * 8192)
        {
            throw new InvalidDataException("Invalid Caltron collection size.");
        }
        var menu = cartridge.ProgramRom.Span[..32768];
        ReadOnlySpan<byte> dispatch = [0xA8, 0x8D, 4, 0x60, 0x8D, 4, 0x60, 0x99, 0xF0, 0xFF,
            0x99, 0xF0, 0xFF, 0x9D, 0, 0x60, 0x9D, 0, 0x60, 0x6C, 0xFC, 0xFF];
        var offset = menu.IndexOf(dispatch);
        if (offset < 6 || menu[offset - 6] != 0xBE || menu[offset - 3] != 0xB9)
        {
            throw new InvalidDataException("Missing Caltron indexed reset.");
        }
        var programs = BinaryPrimitives.ReadUInt16LittleEndian(menu[(offset - 5)..]) - 0x8000;
        var characters = BinaryPrimitives.ReadUInt16LittleEndian(menu[(offset - 2)..]) - 0x8000;
        var count = characters - programs;
        if (programs < 0 || count is < 2 or > 7 || characters + count > menu.Length)
        {
            throw new InvalidDataException("Invalid Caltron parallel tables.");
        }
        var games = new List<byte[]>();
        var selection = new MappedGame(cartridge);
        var used = new HashSet<int> { 0 };
        for (var index = 0; index < count; index++)
        {
            var selector = menu[programs + index];
            var value = menu[characters + index];
            var mapper = selection.CreateMapper();
            mapper.WriteLow(0x6004, value);
            mapper.Write((ushort)(0xFFF0 + value), value, 0);
            mapper.WriteLow((ushort)(0x6000 + selector), value);
            if (value > 3 || selector >= 64 || (selector & 7) >= cartridge.ProgramRom.Length / 32768 ||
                !used.Add(mapper.ProgramOffset(0x8000)))
            {
                throw new InvalidDataException("Repeated or out-of-range Caltron selection.");
            }
            var pages = (selector & 4) switch { 0 => 1, _ => 4 };
            games.Add(selection.Extract(mapper, characterPages: pages));
        }
        return games.ToArray();
    }
}
