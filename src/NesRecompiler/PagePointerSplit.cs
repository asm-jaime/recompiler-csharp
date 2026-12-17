using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class PagePointerSplit(NromCartridge cartridge)
{
    private const int Page = 16384;
    private readonly MappedGame mapped = new(cartridge);

    public byte[][] Extract()
    {
        var menu = cartridge.ProgramRom.Span[..Page];
        ReadOnlySpan<byte> launch = [0xA9, 0x8D, 0x9D, 0, 4, 0xA9, 0x9F, 0x9D, 2, 4, 0xEA, 0xB1, 0, 0x9D, 1, 4, 0xC8,
            0xE8, 0xE8, 0xE8, 0xEA, 0xEA, 0xA9, 0x4C, 0x9D, 0, 4, 0xB1, 0, 0x9D, 2, 4];
        if (menu.IndexOf(launch) < 0)
        {
            return new LaunchTableSplit(cartridge).Extract();
        }
        var lookup = menu.IndexOf((ReadOnlySpan<byte>)[0xA4, 0x32, 0xB9]);
        if (lookup < 0 || menu[lookup..] is not [_, _, _, _, _, 0x85, 3, 0xB9, _, _, 0x85, 2, 0x20, _, _,
                0x65, 2, 0x85, 0, 0xA9, 0, 0x65, 3, 0x85, 1, ..])
        {
            throw new InvalidDataException("Missing page pointers.");
        }
        var high = Offset(menu[(lookup + 3)..]);
        var low = Offset(menu[(lookup + 8)..]);
        var (pages, last) = Count(menu);
        if (high + pages >= Page || low + pages >= Page)
        {
            throw new InvalidDataException("Truncated page pointers.");
        }
        var games = new List<byte[]>();
        for (var page = 1; page <= pages; page++)
        {
            var start = menu[low + page] | (menu[high + page] & 63) << 8;
            var count = 20;
            if (page == pages)
            {
                count = last;
            }
            if (start + count * 8 > Page)
            {
                throw new InvalidDataException("Truncated launch table.");
            }
            for (var index = 0; index < count; index++)
            {
                var game = Launch(menu, menu.Slice(start + index * 8, 8));
                if (!games.Any(previous => previous.AsSpan().SequenceEqual(game)))
                {
                    games.Add(game);
                }
            }
        }
        return games.ToArray();
    }

    private int Offset(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code) & 0x3FFF;

    private (int Pages, int Last) Count(ReadOnlySpan<byte> menu)
    {
        var lookup = menu.IndexOf((ReadOnlySpan<byte>)[0xAD, 0xF1, 7, 0x29, 15, 0xA8, 0xB9]);
        if (lookup < 0 || menu[lookup..] is not [_, _, _, _, _, _, _, _, _, 0x85, 0, 0xB9, _, _, 0x85, 1, 0x4C, ..])
        {
            throw new InvalidDataException("Missing collection size.");
        }
        var pages = Offset(menu[(lookup + 7)..]);
        var last = Offset(menu[(lookup + 12)..]);
        var modes = last - pages;
        if (modes is < 1 or > 16 || last + modes > Page)
        {
            throw new InvalidDataException("Invalid collection sizes.");
        }
        var largest = 0;
        for (var mode = 0; mode < modes; mode++)
        {
            if (menu[pages + mode] < 1 || menu[last + mode] is < 1 or > 20)
            {
                throw new InvalidDataException("Invalid page size.");
            }
            largest = Math.Max(largest, (menu[pages + mode] - 1) * 20 + menu[last + mode]);
        }
        return ((largest + 19) / 20, (largest - 1) % 20 + 1);
    }

    private byte[] Launch(ReadOnlySpan<byte> menu, ReadOnlySpan<byte> row)
    {
        var mapper = mapped.CreateMapper();
        mapper.Write((ushort)(0x9F00 | row[4]), row[3], 0);
        var game = mapped.Extract(mapper, BinaryPrimitives.ReadUInt16BigEndian(row[5..]));
        var helper = BinaryPrimitives.ReadUInt16BigEndian(row[1..]);
        if (helper == 0)
        {
            return game;
        }
        var code = menu[(helper & 0x3FFF)..];
        var startup = new List<byte> { 0xA9, row[0] };
        while (code is not [0x60, ..])
        {
            var size = code switch
            {
                [0x85, _, ..] => 2,
                [0x8D, _, < 8, ..] => 3,
                _ => throw new InvalidDataException("Unknown game parameter routine.")
            };
            startup.AddRange(code[..size]);
            code = code[size..];
        }
        startup.AddRange([0x4C, row[6], row[5]]);
        return new RamLaunch().WithStartup(game, startup.ToArray());
    }
}
