using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class SachenSplit(NromCartridge cartridge)
{
    private ReadOnlySpan<byte> Menu => cartridge.ProgramRom.Span[..32768];

    public byte[][] Extract()
    {
        for (var position = 0; position + 14 <= Menu.Length; position++)
        {
            var copy = Menu.Slice(position, 14);
            if (copy is not [0xBD, _, >= 0x80, 0x9D, 0, 2, 0xE8, 0xE0, var length, 0x90, 0xF5, 0x4C, 0, 2])
            {
                continue;
            }
            var source = Word(copy[1..]) - 0x8000;
            if (source + length > Menu.Length)
            {
                continue;
            }
            var setup = Menu.Slice(source, length);
            if (setup.IndexOf((ReadOnlySpan<byte>)[0x8D, 1, 0x41]) < 0)
            {
                continue;
            }
            for (var start = position - 6; start >= 0; start--)
            {
                if (Menu.Slice(start, 6) is [0xE6, var cursor, 0xA5, var variable, 0xC9, >= 2] && variable == cursor)
                {
                    var prefix = Prefix(Menu[(start + 6)..position], cursor);
                    if (!prefix.IsEmpty)
                    {
                        return Games(prefix, setup, cursor, Menu[start + 5]);
                    }
                }
            }
        }
        return [];
    }

    private ReadOnlySpan<byte> Prefix(ReadOnlySpan<byte> source, byte cursor)
    {
        var end = source.Length;
        if (source is [.., 0xA9, 0, 0xAA, 0x95, 0, 0x9D, 0, 3, 0x9D, 0, 4, 0x9D, 0, 5, 0x9D, 0, 6,
            0xE8, 0xD0, 0xEF, 0xA2, 0])
        {
            end -= 22;
        }
        else if (source is [.., 0x20, _, >= 0x80, 0xA2, 0])
        {
            end -= 5;
        }
        for (var offset = end - 2; offset >= 0; offset--)
        {
            if (source[offset] is 0xA6 or 0xA5 && source[offset + 1] == cursor)
            {
                return source[offset..end];
            }
        }
        return [];
    }

    private byte[][] Games(ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> setup, byte cursor, int count)
    {
        var program = Table(prefix, setup, 5);
        var mirroring = Table(prefix, setup, 7);
        var rows = mirroring - program;
        var graphics = program - rows;
        var packed = PackedTable(setup);
        if (packed >= 0)
        {
            graphics = packed;
            rows = program - graphics;
            if (prefix is not [.., 0xBD, _, >= 0x80, 0x8D, 0xFE, 2] ||
                Word(prefix[^5..]) - 0x8000 != program + rows || mirroring != program + 2 * rows)
            {
                throw new InvalidDataException("Invalid packed register tables.");
            }
        }
        if (graphics < 0 || rows < 1 || rows > count || mirroring + rows > Menu.Length)
        {
            throw new InvalidDataException("Invalid register tables.");
        }
        var programs = new int[count];
        var characters = new int[count];
        var mapper = new MappedGame(cartridge).CreateMapper();
        for (var index = 0; index < rows; index++)
        {
            mapper.WriteLow(0x4100, 5);
            mapper.WriteLow(0x4101, Menu[program + index]);
            mapper.WriteLow(0x4100, 4);
            var bank = Menu[graphics + index];
            if (packed >= 0)
            {
                bank = (byte)((bank >> 1) | ((Menu[program + rows + index] & 1) << 2));
            }
            mapper.WriteLow(0x4101, bank);
            programs[index] = mapper.ProgramOffset(0x8000) / 32768;
            characters[index] = mapper.CharacterOffset(0) / 32768;
        }
        var games = new byte[count][];
        for (var index = 0; index < count; index++)
        {
            var selected = Group(cartridge.ProgramRom.Span, programs, index);
            var tiles = cartridge.CharacterRom.Span;
            if (index < rows && tiles.Length >= 32768)
            {
                tiles = Group(tiles, characters, index);
            }
            var startup = new SachenLaunch(cartridge, cursor, (byte)index);
            var (trainer, entry) = programs[index] switch
            {
                0 => startup.Embedded(prefix),
                _ => startup.Banked(prefix, setup, selected)
            };
            if ((programs[index] & 1) != 0)
            {
                var pair = cartridge.ProgramRom.Span.Slice((programs[index] - 1) * 32768, 65536);
                if (Switches(pair, programs[index]) && Switches(pair, programs[index] - 1))
                {
                    selected = pair;
                }
            }
            var game = new GameImage().Create(141, false, selected, tiles, entry);
            games[index] = new RamLaunch().WithStartup(game, trainer);
        }
        return games;
    }

    private bool Switches(ReadOnlySpan<byte> pair, int bank)
    {
        ReadOnlySpan<byte> select = [0xA9, 5, 0x8D, 0, 0x41, 0xA9, (byte)bank, 0x8D, 1, 0x41, 0x60];
        var offset = pair[..32768].IndexOf(select);
        return offset >= 0 && pair[(32768 + offset)..].StartsWith(select);
    }

    private int PackedTable(ReadOnlySpan<byte> setup)
    {
        for (var position = 0; position + 18 <= setup.Length; position++)
        {
            if (setup[position..] is [0x2A, 0x2A, 0x2A, 0x2A, 0x29, 8, 0xA2, 4, 0x8E, 0, 0x41,
                0x19, _, >= 0x80, 0x4A, 0x8D, 1, 0x41, ..])
            {
                return Word(setup[(position + 12)..]) - 0x8000;
            }
        }
        return -1;
    }

    private ReadOnlySpan<byte> Group(ReadOnlySpan<byte> source, int[] starts, int index)
    {
        var first = starts[index];
        var end = source.Length / 32768;
        foreach (var start in starts)
        {
            if (start > first)
            {
                end = Math.Min(end, start);
            }
        }
        var width = 1;
        while (first % (2 * width) == 0 && first + 2 * width <= end)
        {
            width *= 2;
        }
        return source.Slice(first * 32768, width * 32768);
    }

    private int Table(ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> setup, int register)
    {
        for (var offset = 0; offset + 6 <= prefix.Length; offset++)
        {
            var command = prefix.Slice(offset, 6);
            if (command is [0xBD, _, >= 0x80, 0x8D, var low, 7] &&
                (register == 5 && low == 0x15 || register == 7 && low == 0x16))
            {
                return Word(command[1..]) - 0x8000;
            }
        }
        for (var offset = 0; offset + 11 <= setup.Length; offset++)
        {
            var command = setup.Slice(offset, 11);
            if (command is [0xA9, var port, 0x8D, 0, 0x41, 0xB9, _, >= 0x80, 0x8D, 1, 0x41] && port == register)
            {
                return Word(command[6..]) - 0x8000;
            }
        }
        throw new InvalidDataException("Missing register table.");
    }

    private ushort Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
