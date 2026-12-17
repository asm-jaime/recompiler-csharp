using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class LockedProgramSplit(NromCartridge cartridge)
{
    private const int Page = 16384;
    private ReadOnlySpan<byte> Program => cartridge.ProgramRom.Span;
    private ReadOnlySpan<byte> Fixed => Program.Slice(Page * 7, Page);

    public byte[][] Extract()
    {
        for (var offset = 0; offset + 1280 <= Page * 8; offset += 256)
        {
            var ram = Program.Slice(offset, 1280);
            var load = ram.IndexOf(new byte[] { 0xA2, 0, 0xBD, 0 });
            if (load < 0 || load + 35 > ram.Length || !CopiesPages(ram[load..], offset))
            {
                continue;
            }
            var count = Count(ram);
            if (count < 2)
            {
                continue;
            }
            var games = new List<byte[]>();
            for (var index = 0; index < count; index++)
            {
                var address = BinaryPrimitives.ReadUInt16BigEndian(ram[(0xDC + index * 2)..]);
                if (address is < 0x380 or >= 0x3DC)
                {
                    return [];
                }
                var game = Launch(ram, address - 0x300);
                if (game.Length == 0)
                {
                    return [];
                }
                games.Add(game);
            }
            return games.ToArray();
        }
        return [];
    }

    private bool CopiesPages(ReadOnlySpan<byte> load, int offset)
    {
        var page = load[4];
        if (page is < 0x80 or > 0xFB || (page & 63) != (offset % Page) / 256 ||
            page >= 0xC0 && offset / Page != 7)
        {
            return false;
        }
        for (var index = 0; index < 5; index++)
        {
            var code = load[(2 + index * 6)..];
            if (code is not [0xBD, 0, _, 0x9D, 0, _, ..] || code[2] != page + index || code[5] != 3 + index)
            {
                return false;
            }
        }
        return load[32..] is [0xE8, 0xD0, 0xDF, ..];
    }

    private int Count(ReadOnlySpan<byte> ram)
    {
        ReadOnlySpan<byte> lookup = [0xA5, 0x33, 0x0A, 0xA8, 0xB9, 0xDC, 3, 0x85, 1, 0xC8, 0xB9, 0xDC, 3,
            0x85, 0, 0xA0, 0, 0xB1, 0, 0x99, 0, 3, 0xC8, 0xC0, 20, 0x90, 0xF6];
        if (ram.IndexOf(lookup) < 0)
        {
            return 0;
        }
        for (var index = 0; index + 15 <= ram.Length; index++)
        {
            if (ram[index..] is [0x0A, 0x0A, 0x18, 0x69, 4, 0xA8, 0xB9, _, _, 0x95, 0x3B, 0xCA, 0x88,
                0xD0, 0xF7, ..])
            {
                var table = Word(ram[(index + 7)..]) - 0x300;
                if (table >= 0 && table + 2 < ram.Length && ram[table + 2] <= 18 &&
                    ram[table + 2] == ram[table + 1] + 1)
                {
                    return ram[table + 2];
                }
            }
        }
        return 0;
    }

    private byte[] Launch(ReadOnlySpan<byte> ram, int start)
    {
        var mapper = new MappedGame(cartridge).CreateMapper();
        var repeat = false;
        var locked = false;
        var graphics = -1;
        var immediate = 0;
        var startup = new List<byte>();
        var code = ram.Slice(start, 20);
        for (var step = 0; step < 16; step++)
        {
            if (code is [0x4C, _, 3, ..])
            {
                code = ram.Slice(code[1], 20);
            }
            else if (code is [0x20, _, >= 0xC0, ..])
            {
                graphics = Patterns(Word(code[1..]));
                if (graphics < 0)
                {
                    return [];
                }
                code = code[3..];
            }
            else if (code is [0xA9, var value, ..])
            {
                immediate = value;
                code = code[2..];
            }
            else if (code is [0x85, var variable, ..])
            {
                startup.AddRange([0xA9, (byte)immediate, 0x85, variable]);
                code = code[2..];
            }
            else if (code is [0x8D, _, < 8, ..])
            {
                startup.AddRange([0xA9, (byte)immediate, 0x8D, code[1], code[2]]);
                code = code[3..];
            }
            else if (code is [0x24, _, ..])
            {
                code = code[2..];
            }
            else if (code is [0x8D, _, >= 0xA0, ..])
            {
                var address = Word(code[1..]);
                mapper.Write(address, (byte)immediate, step);
                if (!locked)
                {
                    locked = (address & 0x2000) != 0;
                    repeat = (address & 0x80) != 0;
                }
                code = code[3..];
            }
            else if (locked && (code is [0x4C, _, >= 0x80, ..] or [0x6C, 0xFC, 0xFF, ..] ||
                repeat && code is [0, ..]))
            {
                var size = repeat switch
                {
                    false => 8 * Page,
                    true when mapper.ProgramOffset(0x8000) == mapper.ProgramOffset(0xC000) => Page,
                    _ => 2 * Page
                };
                var end = mapper.ProgramOffset(0xFFFF) + 1;
                var entry = code[0] switch
                {
                    0x4C => Word(code[1..]),
                    _ => Word(Program[(end - 4)..])
                };
                if (entry is < 0x8000 or >= 0xFFFA || end < size)
                {
                    return [];
                }
                var program = Program.Slice(end - size, size);
                ReadOnlySpan<byte> characters = [];
                if (graphics >= 0)
                {
                    characters = Program.Slice(graphics, 8192);
                }
                var board = repeat switch { true => 0, false => 2 };
                var submapper = repeat switch { true => 0, false => 1 };
                var game = new GameImage().Create(board, mapper.Vertical, program, characters, entry, submapper);
                if (startup.Count == 0)
                {
                    return game;
                }
                startup.AddRange([0x4C, (byte)entry, (byte)(entry >> 8)]);
                return new RamLaunch().WithStartup(game, startup.ToArray());
            }
            else
            {
                break;
            }
        }
        return [];
    }

    private int Patterns(int address)
    {
        var select = Fixed[(address & 0x3FFF)..];
        if (select is not [0xA9, < 8, 0x8D, 0, 0x80, 0xA9, 0x80 or 0xA0, 0x4C, _, >= 0xC0, ..])
        {
            return -1;
        }
        var copy = Fixed[(Word(select[8..]) & 0x3FFF)..];
        if (copy is [0x85, 1, 0xA0, 0, 0xA9, 0, 0x85, 0, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20,
            0xAD, 2, 0x20, 0x10, 0xFB, 0xA9, 0, 0x8D, 6, 0x20, 0x8D, 6, 0x20, 0xA2, 32,
            0xB1, 0, 0x8D, 7, 0x20, ..])
        {
            return select[1] * Page + ((select[6] & 63) << 8);
        }
        return -1;
    }

    private ushort Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
