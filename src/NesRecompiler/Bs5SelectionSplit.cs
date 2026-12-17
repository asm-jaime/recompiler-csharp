using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class Bs5SelectionSplit(NromCartridge cartridge)
{
    private const int Page = 8192;
    private ReadOnlySpan<byte> Program => cartridge.ProgramRom.Span;
    private ReadOnlySpan<byte> Characters => cartridge.CharacterRom.Span;

    public byte[][] Extract()
    {
        var menu = Program[^Page..];
        ReadOnlySpan<byte> writer = [0xA5, 0x80, 0xAA, 0x9D, 0, 0xC0, 0xA5, 0x81, 0xAA, 0x9D, 0, 0x80,
            0xE8, 0x9D, 0, 0x84, 0xE8, 0x9D, 0, 0x88, 0xE8, 0x9D, 0, 0x8C, 0xC8, 0xA5, 0x82, 0xAA,
            0x9D, 0xF0, 0xA4, 0x9D, 0xF0, 0xAC, 0xCA, 0x9D, 0xF0, 0xA8, 0xAD, 0xFC, 0xBF, 0x85, 0xDB,
            0xAD, 0xFD, 0xBF, 0x85, 0xDC, 0xA5, 0x83, 0xAA, 0x9D, 0xF0, 0xA0, 0xE8, 0x9D, 0xF0, 0xA4,
            0x4C, 0, 0];
        if (menu.IndexOf(writer) < 0)
        {
            return [];
        }
        var table = Directory(menu);
        var count = Count(menu);
        if (count < 2 || table < 0 || table + 4 * count > menu.Length)
        {
            return [];
        }
        var games = new List<byte[]>();
        for (var index = 0; index < count; index++)
        {
            var row = menu.Slice(table + 4 * index, 4);
            var first = row[3];
            var last = row[2];
            var character = row[1];
            if (first >= last || last >= Program.Length / Page - 1 || character > 28 ||
                (character + 4) * 2048 > Characters.Length)
            {
                return [];
            }
            if (first + 1 == last)
            {
                games.Add(new GameImage().Create(0, cartridge.VerticalMirroring, Program.Slice(first * Page, 2 * Page),
                    Characters.Slice(character * 2048, Page)));
            }
            else if (first == 0 && last % 2 == 0 && character == 16 && Characters.Length >= 65536)
            {
                games.Add(Banked(last, character));
            }
            else
            {
                return [];
            }
        }
        return games.ToArray();
    }

    private int Directory(ReadOnlySpan<byte> menu)
    {
        for (var index = 0; index + 50 <= menu.Length; index++)
        {
            var code = menu[index..];
            if (code is [0xA5, _, 0x85, 0xE4, 0xA9, 0, 0x85, 0xE5, 6, 0xE4, 0x26, 0xE5, 6, 0xE4, 0x26,
                0xE5, 0xA9, _, 0x18, 0x65, 0xE4, 0x85, 6, 0xA9, >= 0xE0, 0x65, 0xE5, 0x85, 7, 0xA0, 0,
                0xB1, 6, 0x85, 0x80, 0xC8, 0xB1, 6, 0x85, 0x81, 0xC8, 0xB1, 6, 0x85, 0x82, 0xC8, 0xB1, 6,
                0x85, 0x83, ..])
            {
                return code[17] + ((code[24] & 31) << 8);
            }
        }
        return -1;
    }

    private int Count(ReadOnlySpan<byte> menu)
    {
        var rows = 0;
        for (var index = 0; index + 10 <= menu.Length; index++)
        {
            var code = menu[index..];
            if (code is [0xA5, var current, 0x18, 0x65, _, 0xCD, _, >= 0xE0, 0x90, 3 or 4, _, ..])
            {
                var subtract = code[(7 + code[9])..];
                if (subtract is [0xED, _, _, 0x85, _, ..] && subtract[4] == current &&
                    BinaryPrimitives.ReadUInt16LittleEndian(subtract[1..]) == BinaryPrimitives.ReadUInt16LittleEndian(code[6..]))
                {
                    return menu[BinaryPrimitives.ReadUInt16LittleEndian(code[6..]) & 8191];
                }
            }
            if (code is [0xA5, _, 0x18, 0x69, 1, 0xCD, _, >= 0xE0, 0xD0, _, ..])
            {
                rows = menu[BinaryPrimitives.ReadUInt16LittleEndian(code[6..]) & 8191];
            }
        }
        return rows;
    }

    private byte[] Banked(byte last, byte character)
    {
        var data = new byte[(last + 2) * Page];
        Program[..((last + 1) * Page)].CopyTo(data);
        Program.Slice(last * Page, Page).CopyTo(data.AsSpan((last + 1) * Page));
        var game = new GameImage().Create(286, cartridge.VerticalMirroring, data,
            Characters.Slice(character * 2048, 32768));
        var entry = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(data.Length - 4));
        byte[] startup = [0x8D, 0xF0, 0xA0, 0x8D, 0xF1, 0xA4, 0x8D, (byte)(0xEF + last), 0xA8,
            0x8D, (byte)(0xF0 + last), 0xAC, 0x8D, character, 0x80, 0x8D, (byte)(character + 1), 0x84,
            0x8D, (byte)(character + 2), 0x88, 0x8D, (byte)(character + 3), 0x8C, 0x4C, (byte)entry, (byte)(entry >> 8)];
        return new RamLaunch().WithStartup(game, startup);
    }
}
