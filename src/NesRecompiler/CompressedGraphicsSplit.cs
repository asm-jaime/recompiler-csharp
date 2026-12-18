using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class CompressedGraphicsSplit(NromCartridge cartridge)
{
    private readonly MappedGame selection = new(cartridge);

    public byte[][] Extract()
    {
        var games = new List<byte[]>();
        var program = cartridge.ProgramRom.Span;
        var mapper = selection.CreateMapper();
        if (cartridge.MapperNumber == 230)
        {
            mapper.SoftReset();
            AddGames(program[131072..], mapper, games);
            if (games.Count != 0)
            {
                games.Insert(0, new GameImage().Create(2, true, program[..131072], [], submapper: 1));
            }
            return games.ToArray();
        }
        AddGames(program[..Math.Min(program.Length, 512 * 1024)], mapper, games);
        if (cartridge.MapperNumber == 233 && program.Length > 512 * 1024)
        {
            mapper.SoftReset();
            AddGames(program[(512 * 1024)..], mapper, games);
        }
        if (games.Count == 1)
        {
            throw new InvalidDataException("Only one usable compressed game.");
        }
        return games.ToArray();
    }

    private void AddGames(ReadOnlySpan<byte> program, CartridgeMapper mapper, List<byte[]> games)
    {
        for (var position = 0; position + 77 <= program.Length; position++)
        {
            var code = program[position..];
            if (code is not [0x48, 0xA9, var bank, 0x8D, 0, 0x80, 0x68, 0x48, 0x0A, 0xA8, 0xB9, _, >= 0x80,
                0x85, 0, 0xB9, _, >= 0x80, 0x85, 1, 0x68, 0x48, 0xA8, 0xB9, _, >= 0x80, 0x85, _, ..] ||
                Word(code[16..]) != Word(code[11..]) + 1 ||
                code[39..] is not [0x68, 0xA8, 0xB9, _, >= 0x80, ..] ||
                code[72..] is not [0x8E, 0, 0x80, 0, 0, ..])
            {
                continue;
            }
            mapper.Write(0x8000, bank, 0);
            var menu = selection.Program(mapper);
            if (menu.IndexOf(code[..77]) < 0)
            {
                continue;
            }
            var tables = new Tables(Word(code[42..]), Word(code[24..]), Word(code[11..]));
            var chipBoundary = 0;
            if (cartridge.MapperNumber == 226)
            {
                chipBoundary = ChipBoundary(menu);
                tables = Replacements(menu, tables);
            }
            ExtractTables(menu, tables, mapper, chipBoundary, games);
            return;
        }
    }

    private void ExtractTables(ReadOnlySpan<byte> menu, Tables tables, CartridgeMapper mapper, int chipBoundary,
        List<byte[]> games)
    {
        var programs = From(menu, tables.Programs);
        var graphics = From(menu, tables.Graphics);
        var pointers = From(menu, tables.Pointers);
        var count = programs.IndexOf((byte)0xFF);
        if (count is < 2 or > 128 || graphics.Length < count || pointers.Length < 2 * count || chipBoundary > count)
        {
            throw new InvalidDataException("Invalid compressed game table size.");
        }
        var patterns = new CompressedPatterns(cartridge, mapper);
        for (var index = 0; index < count; index++)
        {
            if (chipBoundary != 0)
            {
                mapper.Write(0x8001, Convert.ToByte(index < chipBoundary), 0);
            }
            var characters = patterns.Decode(graphics[index], Word(pointers[(2 * index)..]));
            mapper.Write(0x8000, programs[index], 0);
            var selected = selection.Program(mapper);
            var game = new GameImage().Create(0, mapper.Vertical, selected, characters, Word(selected[^2..]));
            if (!games.Any(earlier => earlier.AsSpan().SequenceEqual(game)))
            {
                games.Add(game);
            }
        }
    }

    private int ChipBoundary(ReadOnlySpan<byte> menu)
    {
        for (var offset = 0; offset + 16 <= menu.Length; offset++)
        {
            if (menu[offset..] is [0x48, 0x98, 0xC9, var boundary, 0xB0, 5, 0xA9, 1, 0x8D, 1, 0x80, 0x68,
                0x8D, 0, 0x80, 0x60, ..])
            {
                return boundary;
            }
        }
        return 0;
    }

    private Tables Replacements(ReadOnlySpan<byte> menu, Tables initial)
    {
        for (var offset = 0; offset + 34 <= menu.Length; offset++)
        {
            var patch = menu[offset..];
            if (patch is not [0xA9, >= 0x80, ..] ||
                patch[14..] is not [0xA9, var low, 0x8D, 0x82, 2, 0xA9, var next, 0x8D, 0x87, 2,
                    0xA9, var graphics, 0x8D, 0x8F, 2, 0xA9, var program, 0x8D, 0xA1, 2, ..] || next != low + 1)
            {
                continue;
            }
            var page = patch[1] << 8;
            var pointers = page;
            if (patch[2..] is [0x8D, 0x90, 2, 0x8D, 0xA2, 2, 0x20, _, >= 0x80, 0x8D, 0x88, 2, ..])
            {
                var helper = From(menu, Word(patch[9..]));
                if (helper is not [0xA9, >= 0x80, 0x8D, 0x83, 2, 0x60, ..])
                {
                    throw new InvalidDataException("Missing replacement graphics pointer page.");
                }
                pointers = helper[1] << 8;
            }
            else if (patch[2..] is not [0x8D, 0x83, 2, 0x8D, 0x88, 2, 0x8D, 0x90, 2, 0x8D, 0xA2, 2, ..])
            {
                continue;
            }
            return new Tables(page + program, page + graphics, pointers + low);
        }
        return initial;
    }

    private ReadOnlySpan<byte> From(ReadOnlySpan<byte> menu, int address)
    {
        var start = (address - 0x8000) % menu.Length;
        if (start < 0 || address < 0x8000)
        {
            throw new InvalidDataException("Table outside the menu program.");
        }
        return menu[start..];
    }

    private ushort Word(ReadOnlySpan<byte> source) => BinaryPrimitives.ReadUInt16LittleEndian(source);
    private readonly record struct Tables(int Programs, int Graphics, int Pointers);
}
