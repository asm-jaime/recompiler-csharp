using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class Bmc331Menu(NromCartridge cartridge)
{
    private const int GroupSize = 131072;

    public byte[][] Extract()
    {
        var menu = cartridge.ProgramRom.Span.Slice(GroupSize - 16384, 16384);
        var reset = Word(menu[^4..]);
        if (reset < 0xC000 || menu[(reset - 0xC000)..] is not
            [0x78, 0xD8, 0xA9, 0, 0x8D, 0xFF, 0xEF, 0xA9, _, 0x8D, 0xFF, 0xAF, 0xA9, _, 0x8D, 0xFF, 0xDF, ..])
        {
            return [];
        }
        var startup = menu.Slice(reset - 0xC000 + 7, 10);
        var count = 0;
        for (var index = reset - 0xC000; index + 8 <= menu.Length; index++)
        {
            var code = menu[index..];
            if (code is [0xA9, >= 2 and <= 32 and var slots, 0x85, 0x32, 0xA9, 0, 0x85, 0x33, ..])
            {
                count = slots;
            }
            if (count == 0 || code is not [0x8A, 0x0A, 0xAA, 0xBD, _, >= 0xC0, 0x85, 0, 0xE8, 0xBD, _, _, 0x85, 1,
                0xA0, 0, 0xB1, 0, 0x99, 0, 4, 0xC8, 0xC0, 24, 0x90, 0xF6, 0x4C, 0, 4, ..] ||
                Word(code[4..]) != Word(code[10..]))
            {
                continue;
            }
            return Choices(menu, Word(code[4..]) - 0xC000, count, startup);
        }
        return [];
    }

    private byte[][] Choices(ReadOnlySpan<byte> menu, int table, int count, ReadOnlySpan<byte> startup)
    {
        var end = table + count * 2;
        if (end > menu.Length)
        {
            return [];
        }
        var first = menu.Length;
        var games = new List<byte[]>();
        for (var position = table; position < end; position += 2)
        {
            var address = Word(menu[position..]) - 0xC000;
            if (address < end || address + 24 > menu.Length)
            {
                return [];
            }
            first = Math.Min(first, address);
            var game = Launch(menu.Slice(address, 24), startup);
            if (game.Length == 0)
            {
                return [];
            }
            games.Add(game);
        }
        if (first != end)
        {
            return [];
        }
        return games.ToArray();
    }

    private byte[] Launch(ReadOnlySpan<byte> code, ReadOnlySpan<byte> startup)
    {
        if (code is not [0xA9, var mode, 0x8D, 0xFF, 0xEF, ..])
        {
            return [];
        }
        var group = (mode & 3) * GroupSize;
        var program = cartridge.ProgramRom.Span.Slice(group, GroupSize);
        var graphics = cartridge.CharacterRom.Span.Slice(group, GroupSize);
        var size = 5;
        if ((mode & 8) != 0)
        {
            if (code[5..] is not [0xA9, var bank, 0x8D, 0xFF, 0xBF, ..])
            {
                return [];
            }
            size = code[10..] switch
            {
                [0x8D, 0xFF, 0xDF, ..] => 13,
                [0xA9, _, 0x8D, 0xFF, 0xDF, ..] => 15,
                _ => 0
            };
            program = program.Slice(((bank & 7) >> 1) * 32768, 32768);
            startup = [];
        }
        if (size == 0 || code[size..] is not ([0x6C, 0xFC, 0xFF, ..] or [0x4C, _, >= 0x80, ..]))
        {
            return [];
        }
        var entry = code[size] switch
        {
            0x4C => Word(code[(size + 1)..]),
            _ => Word(program[^4..])
        };
        var image = new GameImage().Create(331, (mode & 4) == 0, program, graphics, entry);
        return new RamLaunch().WithStartup(image, [.. startup, .. code[..size], 0x4C, (byte)entry, (byte)(entry >> 8)]);
    }

    private ushort Word(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code);
}
