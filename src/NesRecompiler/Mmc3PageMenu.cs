using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed partial class Mmc3PageMenu(NromCartridge cartridge)
{
    private const int Group = 131072;

    public byte[][] Extract()
    {
        var menu = ReadMenu();
        var directory = 0xDC;
        var count = new RamPageDirectory().Count(menu);
        if (cartridge.MapperNumber is 205 or 432)
        {
            directory = 0xE0;
            count = RealtecCount(menu);
        }
        if (count < 2)
        {
            return [];
        }
        var games = new List<byte[]>();
        for (var index = 0; index < count; index++)
        {
            var address = BinaryPrimitives.ReadUInt16BigEndian(menu[(directory + index * 2)..]);
            if (address < 0x300 || address >= 0x300 + directory)
            {
                return [];
            }
            var code = menu.Slice(address - 0x300, 20);
            var game = cartridge.MapperNumber switch
            {
                49 => PageOrBlock(code),
                134 => LockedBlock(code),
                205 or 432 => RealtecBlock(menu, code),
                348 or 366 => BankedBlock(menu, code),
                _ => []
            };
            if (game.Length == 0 || games.Any(other => other.AsSpan().SequenceEqual(game)))
            {
                return [];
            }
            games.Add(game);
        }
        return games.ToArray();
    }

    private ReadOnlySpan<byte> ReadMenu()
    {
        if (cartridge.MapperNumber is 205 or 432)
        {
            return GraphicsMenu(cartridge.ProgramRom.Span[..(2 * Group)]);
        }
        if (cartridge.MapperNumber is 348 or 366)
        {
            return BankedMenu();
        }
        var pages = cartridge.MapperNumber switch { 134 => 5, _ => 4 };
        var end = cartridge.MapperNumber switch { 134 => Group * 2, _ => Group };
        var window = cartridge.ProgramRom.Span.Slice(end - 8192, 8192);
        for (var index = 0; index + 5 + pages * 6 <= window.Length; index++)
        {
            var loader = window[index..];
            if (loader is not [0xA2, 0, 0xBD, 0, >= 0xE0 and var source, 0x9D, 0, 3, ..] ||
                source + pages > 256 || !CopiesPages(loader[2..], source, pages))
            {
                continue;
            }
            return window.Slice((source - 0xE0) * 256, pages * 256);
        }
        return [];
    }

    private bool CopiesPages(ReadOnlySpan<byte> loop, int source, int count)
    {
        for (var page = 0; page < count; page++)
        {
            if (loop is not [0xBD, 0, var bank, 0x9D, 0, var destination, ..] ||
                bank != source + page || destination != 3 + page)
            {
                return false;
            }
            loop = loop[6..];
        }
        if (cartridge.MapperNumber is 348 or 366)
        {
            return loop is [0xBD, 0, >= 0x80 and < 0xA0, 0x9D, 0, 7, 0xE8, 0xD0, 0xDF, ..];
        }
        return loop is [0xE8, 0xD0, var branch, ..] && branch == 253 - count * 6;
    }

    private byte[] PageOrBlock(ReadOnlySpan<byte> code)
    {
        if (code is [0xA9, 0, 0x85, 0, 0xEA, 0xA9, 0, 0x8D, 0, 0x68, 0x4C, _, >= 0x80, ..])
        {
            var entry = BinaryPrimitives.ReadUInt16LittleEndian(code[11..]);
            return new GameImage().Create(49, cartridge.VerticalMirroring, cartridge.ProgramRom.Span[..Group],
                cartridge.CharacterRom.Span[..Group], entry);
        }
        if (code is not [0xA9, var block, 0x8D, _, 0x68, 0xA9, 0, 0x8D, 1, 0xA0, 0x6C, 0xFC, 0xFF, ..] ||
            (block & 1) == 0)
        {
            return [];
        }
        var mapper = new MappedGame(cartridge).CreateMapper();
        mapper.WriteLow((ushort)(0x6800 | code[3]), block);
        return new Mmc3Game(cartridge).Extract(mapper, null);
    }

    private byte[] LockedBlock(ReadOnlySpan<byte> code)
    {
        if (code is not [0xA9, var block, 0x8D, 1, 0x60, 0xA9, 0x80, 0x8D, 0, 0x60, ..] ||
            code[10..] is not ([0x4C, _, >= 0x80, ..] or [0x6C, 0xFC, 0xFF, ..]))
        {
            return [];
        }
        var mapper = new MappedGame(cartridge).CreateMapper();
        mapper.WriteLow(0x6001, block);
        mapper.WriteLow(0x6000, 0x80);
        int? entry = code[10] switch
        {
            0x4C => BinaryPrimitives.ReadUInt16LittleEndian(code[11..]),
            _ => null
        };
        return new Mmc3Game(cartridge).Extract(mapper, entry);
    }
}
