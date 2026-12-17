using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class FixedGroupSplit(NromCartridge cartridge)
{
    private const int Bank = 32768;
    private ReadOnlySpan<byte> Program => cartridge.ProgramRom.Span;

    public byte[][] ColorDreams()
    {
        var characters = cartridge.CharacterRom.Span;
        var count = Program.Length / (2 * Bank) - 1;
        if (count is < 2 or > 15 || Program.Length % (2 * Bank) != 0 || characters.Length != Program.Length)
        {
            return [];
        }
        var menu = Program[..Bank];
        for (var offset = 0; offset + 11 <= menu.Length; offset++)
        {
            if (menu.Slice(offset, 11) is not [0xA2, 0, 0xBD, _, >= 0x80, 0x9D, 0, 3, 0xE8, 0xD0, 0xF7])
            {
                continue;
            }
            var source = BinaryPrimitives.ReadUInt16LittleEndian(menu[(offset + 3)..]) & 0x7FFF;
            if (source + 256 > menu.Length ||
                menu.Slice(source, 20) is not [0xA6, _, 0xBD, >= 20, 3, 0x8D, _, >= 0x60 and < 0x80,
                    0xEA, 0xEA, 0xA9, 0, 0x8D, _, >= 0x80, 0xEA, 0xEA, 0x6C, 0xFC, 0xFF])
            {
                continue;
            }
            var routine = menu.Slice(source, 256);
            var table = routine[3];
            if (table + count > routine.Length)
            {
                throw new InvalidDataException("Truncated group selectors.");
            }
            var games = new List<byte[]>();
            var selections = new HashSet<byte>();
            foreach (var selector in routine.Slice(table, count))
            {
                if (!selections.Add(selector) || (selector & 15) == 0 || (selector & 15) > count || (selector >> 4) > count)
                {
                    throw new InvalidDataException("Invalid program or character group.");
                }
                var mapper = new MappedGame(cartridge).CreateMapper();
                mapper.WriteLow(BinaryPrimitives.ReadUInt16LittleEndian(routine[6..]), selector);
                mapper.Write(BinaryPrimitives.ReadUInt16LittleEndian(routine[13..]), 0, 0);
                games.Add(new GameImage().Create(46, mapper.Vertical, Program.Slice(mapper.ProgramOffset(0x8000), 2 * Bank),
                    characters.Slice(mapper.CharacterOffset(0), 2 * Bank)));
            }
            return games.ToArray();
        }
        return [];
    }

    public byte[][] Bmc51()
    {
        var menu = Program[..Bank];
        for (var offset = 0; offset + 14 <= menu.Length; offset++)
        {
            if (menu.Slice(offset, 14) is not [0xA0, 0, 0xB9, _, >= 0x80, 0x99, 0, 3, 0xC8, 0xD0, 0xF7, 0x4C, 0, 3])
            {
                continue;
            }
            var source = BinaryPrimitives.ReadUInt16LittleEndian(menu[(offset + 3)..]) & 0x7FFF;
            if (source + 256 > menu.Length ||
                menu.Slice(source, 35) is not [0xA5, var slot, 0x0A, 0xAA, 0xBD, var graphics, 3, 0x8D, 0, 0x80,
                    0xBD, var high, 3, 0xF0, 3, 0x20, _, 3, 0xA6, var index, 0xBD, var modes, 3, 0x8D, 0, 0x60,
                    0xBD, var banks, 3, 0x8D, 0, 0x80, 0x6C, 0xFC, 0xFF] || slot != index || graphics + 1 != high)
            {
                continue;
            }
            var count = modes - banks;
            if (count < 2 || modes + count > 256 || graphics + count * 2 != banks)
            {
                throw new InvalidDataException("Inconsistent game selection tables.");
            }
            var games = new byte[count][];
            var table = menu.Slice(source, 256);
            for (var game = 0; game < count; game++)
            {
                games[game] = Select(table[banks + game], table[modes + game],
                    table[graphics + game * 2], table[high + game * 2]);
            }
            return games;
        }
        return [];
    }

    private byte[] Select(byte bank, byte mode, byte graphics, byte high)
    {
        if (bank > 15 || graphics > 15 || (mode & ~0x12) != 0 || high != 0 && high is < 0x80 or > 0xE0)
        {
            throw new InvalidDataException("Invalid game selection.");
        }
        if ((mode & 2) == 0)
        {
            return Switched(bank, mode);
        }
        var mapper = new MappedGame(cartridge).CreateMapper();
        mapper.WriteLow(0x6000, mode);
        mapper.Write(0x8000, bank, 0);
        ReadOnlySpan<byte> characters = [];
        if (high != 0)
        {
            characters = Program.Slice(graphics * Bank + ((high - 0x80) << 8), 8192);
        }
        var program = Program.Slice(bank * Bank, Bank);
        if (mapper.Vertical && mapper.LowProgramBank is { } low)
        {
            if (low != 4 * bank + 3)
            {
                var helper = Program.Slice(low * 8192, 8192);
                ReadOnlySpan<byte> select = [0xA9, (byte)(low / 4), 0x8D, 0, 0x80];
                ReadOnlySpan<byte> restore = [0xA9, bank, 0x8D, 0, 0x80];
                var load = helper.IndexOf(select);
                if (bank > 0 && load >= 0 && helper[load..].IndexOf(restore) > 0)
                {
                    var switched = new byte[(low / 4 + 1) * Bank];
                    program.CopyTo(switched.AsSpan(bank * Bank));
                    Program.Slice(low / 4 * Bank, Bank).CopyTo(switched.AsSpan(low / 4 * Bank));
                    return Start(switched, characters, bank, mode);
                }
                var extended = new byte[Bank + 16384];
                program.CopyTo(extended);
                helper.CopyTo(extended.AsSpan(extended.Length - 8192));
                program = extended;
            }
            return new GameImage().Create(51, true, program, characters);
        }
        return new GameImage().Create(0, mapper.Vertical, program, characters);
    }

    private byte[] Switched(byte bank, byte mode)
    {
        var program = new byte[8 * Bank];
        Program.Slice((bank & 12) * Bank, 4 * Bank).CopyTo(program.AsSpan(4 * Bank));
        return Start(program, [], (byte)(bank | 4), mode);
    }

    private byte[] Start(byte[] program, ReadOnlySpan<byte> characters, byte bank, byte mode)
    {
        byte[] setup = [0xA9, bank, 0x8D, 0, 0x80, 0xA9, mode, 0x8D, 0, 0x60, 0x6C, 0xFC, 0xFF];
        byte[] copy = [0xA2, (byte)(setup.Length - 1), 0xBD, 14, 0x80, 0x9D, 0, 3, 0xCA, 0x10, 0xF7, 0x4C, 0, 3];
        copy.CopyTo(program, 0);
        setup.CopyTo(program, copy.Length);
        return new GameImage().Create(51, true, program, characters, 0x8000);
    }
}
