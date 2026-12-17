using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class RamSelectorSplit(NromCartridge cartridge)
{
    public byte[][] Extract()
    {
        var menu = cartridge.ProgramRom.Span[..32768];
        for (var offset = 0; offset + 27 <= menu.Length; offset++)
        {
            if (menu.Slice(offset, 27) is not [0xA5, var index, 0x0A, 0xA8, 0xB9, _, >= 0x80, 0x85, 1, 0xC8,
                0xB9, _, _, 0x85, 0, 0xA0, 0, 0xB1, 0, 0x99, 0, 4, 0xC8, 0xC0, 0x14, 0x90, 0xF6] ||
                !menu.Slice(offset + 5, 2).SequenceEqual(menu.Slice(offset + 11, 2)))
            {
                continue;
            }
            var count = Options(menu[..offset], index);
            var table = BinaryPrimitives.ReadUInt16LittleEndian(menu[(offset + 5)..]) & 0x7FFF;
            if (count < 2 || table + count * 2 > menu.Length)
            {
                throw new InvalidDataException("Missing game address table.");
            }
            var games = new byte[count][];
            for (var game = 0; game < count; game++)
            {
                var target = BinaryPrimitives.ReadUInt16BigEndian(menu[(table + game * 2)..]);
                if (target is < 0x8000 or > 0xFFEC)
                {
                    throw new InvalidDataException("Invalid game launch address.");
                }
                games[game] = Select(menu, menu.Slice(target - 0x8000, 13));
            }
            return games;
        }
        return [];
    }

    private int Options(ReadOnlySpan<byte> menu, byte index)
    {
        for (var offset = menu.Length - 12; offset >= Math.Max(0, menu.Length - 128); offset--)
        {
            if (menu.Slice(offset, 12) is [0xA5, var current, 0xC9, > 0 and < 128, 0xD0, 4, 0xA9, 0xFF, 0x85,
                var reset, 0xE6, var advance] && current == index && current == reset && current == advance)
            {
                return menu[offset + 3] + 1;
            }
        }
        return 0;
    }

    private byte[] Select(ReadOnlySpan<byte> menu, ReadOnlySpan<byte> code)
    {
        if (code[0] != 0xA9 || code[10] != 0x4C)
        {
            throw new InvalidDataException("Unsupported game launch.");
        }
        var startup = new List<byte>();
        var selection = code[..5];
        if (code[2] is 0x20 or 0xEA)
        {
            if (code[2] == 0x20)
            {
                var target = BinaryPrimitives.ReadUInt16LittleEndian(code[3..]);
                Configure(menu, target, code[1], startup);
            }
            selection = code[5..10];
        }
        else if (code[5..10] is [0xA9, _, 0x8D, _, < 8])
        {
            startup.AddRange(code[5..10]);
        }
        if (selection is not [0xA9, _, 0x8D, _, >= 0x80])
        {
            throw new InvalidDataException("Missing address latch write.");
        }
        var mapped = new MappedGame(cartridge);
        var mapper = mapped.CreateMapper();
        mapper.Write(BinaryPrimitives.ReadUInt16LittleEndian(selection[3..]), selection[1], 0);
        var game = mapped.Extract(mapper, BinaryPrimitives.ReadUInt16LittleEndian(code[11..]));
        if (startup.Count == 0)
        {
            return game;
        }
        startup.AddRange(code[10..]);
        return new RamLaunch().WithStartup(game, startup.ToArray());
    }

    private void Configure(ReadOnlySpan<byte> menu, ushort target, byte value, List<byte> startup)
    {
        if (target is < 0x8000 or > 0xFFF0)
        {
            throw new InvalidDataException("Invalid settings address.");
        }
        var routine = menu[(target - 0x8000)..];
        if (routine[..16] is [0x0A, 0x0A, 0x0A, 0xA8, 0xA2, 7, 0xB9, _, >= 0x80, 0x95, var page,
            0x88, 0xCA, 0x10, 0xF7, 0x60])
        {
            var table = BinaryPrimitives.ReadUInt16LittleEndian(routine[7..]) & 0x7FFF;
            Copy(menu, table + (byte)(value << 3) - 7, page, 8, startup);
            return;
        }
        if (routine[..15] is [0x8D, _, < 8, 0xA0, > 0, 0xB9, _, >= 0x80, 0x99, _, < 8, 0x88, 0xD0, 0xF7, 0x60])
        {
            startup.AddRange([0xA9, value, 0x8D, routine[1], routine[2]]);
            var source = BinaryPrimitives.ReadUInt16LittleEndian(routine[6..]) & 0x7FFF;
            var destination = BinaryPrimitives.ReadUInt16LittleEndian(routine[9..]);
            Copy(menu, source + 1, destination + 1, routine[4], startup);
            return;
        }
        throw new InvalidDataException("Unrecognized game settings routine.");
    }

    private void Copy(ReadOnlySpan<byte> menu, int source, int destination, int length, List<byte> startup)
    {
        if (source < 0 || source + length > menu.Length || destination + length > 2048 || length > 100)
        {
            throw new InvalidDataException("Invalid game settings copy.");
        }
        foreach (var value in menu.Slice(source, length))
        {
            startup.AddRange([0xA9, value, 0x8D, (byte)destination, (byte)(destination >> 8)]);
            destination++;
        }
    }
}
