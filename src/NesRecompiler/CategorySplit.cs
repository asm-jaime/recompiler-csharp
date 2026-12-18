using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class CategorySplit(NromCartridge cartridge, int availableGraphics = int.MaxValue, int brokenPage = -1)
{
    private byte RecordSize => cartridge.MapperNumber switch
    {
        228 => 18,
        _ => 16
    };

    private byte MenuPage => cartridge.MapperNumber switch
    {
        228 => 0x80,
        _ => 0xC0
    };

    public byte[][] Extract()
    {
        ReadOnlySpan<byte> launch = [0xA6, 0x33, 0xF0, 16, 0x18, 0xA9, RecordSize, 0x65, 0, 0x85, 0, 0xA9, 0,
            0x65, 1, 0x85, 1, 0xCA, 0x10, 0xEE, 0xA0, 0, 0xB1, 0, 0x99, 0, 4, 0xC8, 0xC0, RecordSize, 0x90, 0xF6];
        var program = cartridge.ProgramRom.Span;
        for (var page = 0; page + 16384 <= program.Length; page += 16384)
        {
            if (page / 32768 == brokenPage)
            {
                continue;
            }
            var menu = program.Slice(page, 16384);
            var start = menu.IndexOf(launch);
            if (start < 0)
            {
                continue;
            }
            var offsets = FindLaunchers(menu, start);
            var games = new List<byte[]>();
            var launcher = new CategoryLaunch(cartridge);
            foreach (var offset in offsets)
            {
                if (offset < 0 || offset + RecordSize > menu.Length)
                {
                    throw new InvalidDataException("Launcher outside the menu page.");
                }
                var record = menu.Slice(offset, RecordSize);
                var game = cartridge.MapperNumber switch
                {
                    228 => new IndirectStoreLaunch(cartridge, availableGraphics, brokenPage).Extract(menu, record),
                    _ => launcher.Extract(menu, record)
                };
                if (game is not null && !games.Any(previous => previous.AsSpan().SequenceEqual(game)))
                {
                    games.Add(game);
                }
            }
            if (games.Count < 2 && availableGraphics >= cartridge.CharacterRom.Length)
            {
                throw new InvalidDataException("Missing game choices.");
            }
            return games.ToArray();
        }
        return [];
    }

    private List<int> FindLaunchers(ReadOnlySpan<byte> menu, int start)
    {
        for (var position = start - 6; position >= Math.Max(0, start - 96); position--)
        {
            var call = menu.Slice(position, 6);
            if (MenuPage == 0xC0 && call is [0x20, _, >= 0xC0, 0x4C, _, >= 0xC0] && Offset(call[4..]) == start + 20)
            {
                return Indirect(menu, Offset(call[1..]));
            }
        }
        var tables = new List<int>();
        var current = start - 8;
        while (current >= 0 && menu.Slice(current, 8) is [0xA9, var low, 0x85, 0, 0xA9, var high, 0x85, 1] &&
            (high & 0xC0) == MenuPage)
        {
            tables.Insert(0, ((high & 63) << 8) | low);
            if (current < 10 || menu.Slice(current - 2, 2) is not [0xD0, _])
            {
                break;
            }
            current -= tables.Count switch
            {
                1 => 10,
                _ => 14
            };
        }
        if (tables.Count < 2)
        {
            throw new InvalidDataException("Missing game categories.");
        }
        return Rows(menu, tables, LastSize(menu[..start]), false, []);
    }

    private int LastSize(ReadOnlySpan<byte> controls)
    {
        for (var offset = 0; offset + 16 <= controls.Length; offset++)
        {
            var code = controls.Slice(offset, 16);
            if (code is [0xA5, 0x33, 0xA0, > 0, 0xA6, 0x32, 0xE0, _, 0xF0, 2, 0xA0, _, 0xC9, 0, 0xD0, 2])
            {
                return code[3];
            }
            if (code is [0xA4, 0x33, 0xD0, _, 0xA6, 0x32, 0xE0, _, 0xD0, 8, 0xA2, _, 0x86, 0x32, 0xA0, > 0])
            {
                return code[15];
            }
        }
        throw new InvalidDataException("Missing last category size.");
    }

    private List<int> Indirect(ReadOnlySpan<byte> menu, int start)
    {
        var code = menu[start..];
        if (code is not [0xA4, 0x32, 0xB9, _, >= 0xC0, 0x85, 3, 0xB9, _, >= 0xC0, 0x85, 2, 0xA5, 0x33, 0x0A,
            0xA8, 0xB1, 2, 0x85, 0, 0xC8, 0xB1, 2, 0x85, 1, 0x60, ..])
        {
            throw new InvalidDataException("Invalid game pointer lookup.");
        }
        var high = Offset(code[3..]);
        var low = Offset(code[8..]);
        var mode = menu.IndexOf((ReadOnlySpan<byte>)[0x8D, 0xF1, 0x5F]);
        var limits = menu.IndexOf((ReadOnlySpan<byte>)[0xAD, 0xF1, 0x5F, 0x29, 15, 0xA8, 0xB9]);
        if (mode < 2 || menu[mode - 2] != 0xA9 || limits < 0 ||
            limits + 16 > menu.Length || menu.Slice(limits + 9, 7) is not [0x85, 0, 0xB9, _, >= 0xC0, 0x85, 1])
        {
            throw new InvalidDataException("Missing game list sizes.");
        }
        var index = menu[mode - 1] & 15;
        var groups = Offset(menu[(limits + 7)..]) + index;
        var tail = Offset(menu[(limits + 12)..]) + index;
        if (groups >= menu.Length || tail >= menu.Length || menu[groups] < 2 || menu[groups] > low - high ||
            low + menu[groups] >= menu.Length)
        {
            throw new InvalidDataException("Invalid category boundaries.");
        }
        var tables = new List<int>();
        for (var number = 1; number <= menu[groups]; number++)
        {
            tables.Add(Offset([menu[low + number], menu[high + number]]));
        }
        for (var offset = 0; offset + 16 <= menu.Length; offset++)
        {
            var cursor = menu.Slice(offset, 16);
            if (cursor is [0xCA, 0x86, 0x32, 0xE0, 1, 0xD0, 4, 0xA0, > 0, 0xD0, 2, 0xA0, > 0, 0x88, 0x84, 0x33])
            {
                return Rows(menu, tables, menu[tail], true, [cursor[8], cursor[12]]);
            }
        }
        return Rows(menu, tables, menu[tail], true, []);
    }

    private List<int> Rows(ReadOnlySpan<byte> menu, List<int> tables, int last, bool indirect,
        ReadOnlySpan<byte> cursorSizes)
    {
        var width = indirect switch
        {
            true => 2,
            false => RecordSize
        };
        var offsets = new List<int>();
        for (var index = 0; index < tables.Count; index++)
        {
            var start = tables[index];
            var end = start + width * last;
            if (index + 1 < tables.Count)
            {
                end = tables[index + 1];
                if (!cursorSizes.IsEmpty)
                {
                    end = start + width * cursorSizes[Math.Min(index, 1)];
                }
            }
            if (end > menu.Length || end <= start || (end - start) % width != 0 || end - start > 256 * width)
            {
                throw new InvalidDataException("Invalid game list.");
            }
            for (var row = start; row < end; row += width)
            {
                var offset = row;
                if (indirect)
                {
                    offset = Offset(menu[row..]);
                }
                offsets.Add(offset);
            }
        }
        return offsets;
    }

    private int Offset(ReadOnlySpan<byte> bytes)
    {
        var address = BinaryPrimitives.ReadUInt16LittleEndian(bytes);
        if (address < 0xC000)
        {
            throw new InvalidDataException("Invalid menu address.");
        }
        return address & 0x3FFF;
    }
}
