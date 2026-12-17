using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class LowAddressSplit(NromCartridge cartridge)
{
    private const int Size = 8192;
    private readonly MappedGame mapped = new(cartridge);

    public byte[][] Extract()
    {
        var program = cartridge.ProgramRom.Span;
        for (var start = 0; start + Size <= program.Length; start += Size)
        {
            var menu = program.Slice(start, Size);
            for (var offset = 0; offset + 25 <= Size; offset++)
            {
                var code = menu[offset..];
                if (code is not [0xA5, _, 0x0A, 0x48, 0xA8, 0xB1, 0x82, 0x0A, 0x0A, 0x0A, 0x0A, 0xA8, 0xA2, 0,
                    0x20, _, _, 0x68, 0xA8, 0xC8, 0xB1, 0x82, 0x8D, 1, 4, ..])
                {
                    continue;
                }
                var copy = menu[Offset(code[15..])..];
                if (copy is not [0xB9, _, _, 0x9D, 0, 4, 0xC8, 0xE8, 0xE0, 16, 0xD0, 0xF4, 0x60, ..])
                {
                    continue;
                }
                var table = Offset(copy[1..]);
                var (options, count) = Directory(menu, start / Size);
                var games = new byte[count][];
                for (var index = 0; index < count; index++)
                {
                    var item = options + index * 2;
                    var address = table + ((menu[item] & 15) << 4);
                    if (address + 16 > Size)
                    {
                        throw new InvalidDataException("Truncated bank command.");
                    }
                    games[index] = Launch(menu.Slice(address, 16), menu[item + 1]);
                }
                return games;
            }
        }
        return [];
    }

    private ushort Word(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code);

    private int Offset(ReadOnlySpan<byte> code) => Word(code) & (Size - 1);

    private (int Options, int Count) Directory(ReadOnlySpan<byte> menu, int bank)
    {
        for (var position = 0; position + 28 <= menu.Length; position++)
        {
            var code = menu[position..];
            if (code is not [0xA2, _, 0xBD, _, _, 0x9D, 0, 6, 0xCA, 0x10, 0xF7, 0x20, 0, 6, 0xD0, 6,
                0xA9, _, 0x20, _, _, 0x60, 0xA9, _, 0x20, _, _, 0x60, ..] || Word(code[19..]) != Word(code[25..]))
            {
                continue;
            }
            var check = menu[Offset(code[3..])..];
            var lookup = menu[Offset(code[19..])..];
            if (check is not [0xA9, var value, 0x8D, _, >= 0x60 and < 0x80, 0xAE, _, >= 0xA0 and < 0xC0,
                0x8D, _, >= 0x60 and < 0x80, 0xE0, var expected, 0x60, ..] ||
                lookup is not [0x0A, 0x0A, 0x0A, 0x18, 0xE9, 7, 0xA8, 0xB9, _, _, 0xD0, 5, 0xA0, 1, 0x84, _, 0x88,
                    0xC8, 0xA2, 0, 0xB9, _, _, 0x95, 0x80, 0xC8, 0xE8, 0xE0, 8, 0xD0, 0xF5, ..])
            {
                continue;
            }
            var mapper = mapped.CreateMapper();
            mapper.Write(0x8000, 7, 0);
            mapper.Write(0x8001, (byte)bank, 1);
            mapper.WriteLow(Word(check[3..]), value);
            var selected = code[17];
            if (cartridge.ProgramRom.Span[mapper.ProgramOffset(Word(check[6..]))] != expected)
            {
                selected = code[23];
            }
            var directory = Offset(lookup[21..]) + 8 * (selected - 1);
            if (directory < 0 || directory + 8 > Size || menu[directory] != selected)
            {
                throw new InvalidDataException("Invalid menu directory.");
            }
            var count = menu[directory + 1];
            var options = Offset(menu[(directory + 3)..]);
            if (count is < 2 or > 128 || menu[directory + 2] != count - 1 || options + 2 * count > Size)
            {
                throw new InvalidDataException("Invalid menu options.");
            }
            return (options, count);
        }
        throw new InvalidDataException("Missing active menu.");
    }

    private byte[] Launch(ReadOnlySpan<byte> code, byte option)
    {
        if (code is not [0xA9, _, ..])
        {
            throw new InvalidDataException("Missing selection parameter.");
        }
        code = code[2..];
        var mapper = mapped.CreateMapper();
        ushort selector = 0;
        var startup = new List<byte>();
        while (code is [0x8D, _, _, ..])
        {
            var address = Word(code[1..]);
            if (address < 0x800)
            {
                startup.AddRange([0xA9, option, 0x8D, code[1], code[2]]);
            }
            else if (address is < 0x6000 or >= 0x8000 || !mapper.WriteLow(address, option))
            {
                throw new InvalidDataException("Invalid outer group register.");
            }
            else
            {
                selector = address;
            }
            code = code[3..];
        }
        var entry = code switch
        {
            [0x6C, 0xFC, 0xFF, ..] => Word(cartridge.ProgramRom.Span[mapper.ProgramOffset(0xFFFC)..]),
            [0x4C, _, >= 0x80, ..] => Word(code[1..]),
            _ => throw new InvalidDataException("Invalid group entry.")
        };
        byte[] game;
        if ((selector & 8) != 0 && HasSubgroups(mapper, selector))
        {
            const int group = 131072;
            var program = mapper.ProgramOffset(0x8000) & -group;
            var characters = mapper.CharacterOffset(0) & -group;
            if (program + group > cartridge.ProgramRom.Length || characters + group > cartridge.CharacterRom.Length)
            {
                throw new InvalidDataException("Truncated banked group.");
            }
            game = new GameImage().Create(287, mapper.Vertical, cartridge.ProgramRom.Span.Slice(program, group),
                cartridge.CharacterRom.Span.Slice(characters, group), entry);
            startup.AddRange([0xA9, option, 0x8D, (byte)selector, (byte)(selector >> 8)]);
        }
        else
        {
            game = new Mmc3Game(cartridge).Extract(mapper, entry);
        }
        if (startup.Count == 0)
        {
            return game;
        }
        startup.AddRange([0x4C, (byte)entry, (byte)(entry >> 8)]);
        return new RamLaunch().WithStartup(game, startup.ToArray());
    }

    private bool HasSubgroups(CartridgeMapper mapper, ushort selector)
    {
        var program = cartridge.ProgramRom.Span.Slice(mapper.ProgramOffset(0x8000), 32768);
        for (var offset = 0; offset + 11 <= program.Length; offset++)
        {
            if (program[offset..] is [8, 9, var mask, 0xEA, 0xEA, 0xAA, 0x9D, 0, >= 0x60 and < 0x80, 0x28, 0x60, ..] &&
                mask == (selector & 15))
            {
                return true;
            }
        }
        return false;
    }
}
